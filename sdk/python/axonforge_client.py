"""Read-only AxonForge v1 API client; credentials are supplied by the caller."""
from datetime import datetime, timedelta, timezone
import json
import math
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode, urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener, ProxyHandler
from uuid import UUID


class AxonForgeError(Exception):
    """A safe error, without response bodies or credentials."""
    def __init__(self, message: str, status: int | None = None):
        super().__init__(message)
        self.status = status


class _NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def _id(value: str | UUID) -> str:
    result = UUID(str(value))
    if not result.int:
        raise ValueError("Identifier cannot be empty")
    return str(result)


def _range(start: datetime, end: datetime, max_days: int = 7) -> dict[str, str]:
    if start.utcoffset() is None or end.utcoffset() is None:
        raise ValueError("Explicit timezone-aware bounds required")
    start, end = start.astimezone(timezone.utc), end.astimezone(timezone.utc)
    if end <= start or end - start > timedelta(days=max_days):
        raise ValueError("Invalid recording interval")
    return {"observedFrom": start.isoformat(), "observedToExclusive": end.isoformat()}


def _page(page: int, page_size: int, search: str | None) -> dict[str, str | int]:
    if not isinstance(page, int) or page < 1 or page_size not in (10, 25, 50, 100):
        raise ValueError("Invalid page or page size")
    if search is not None and len(search.strip()) > 100:
        raise ValueError("Search exceeds 100 characters")
    params: dict[str, str | int] = {"page": page, "pageSize": page_size}
    if search and search.strip():
        params["search"] = search.strip()
    return params


class AxonForgeClient:
    """Scope comes from an existing bearer session or approved CorePlatform key.

    CorePlatform credentials support only asset list/detail; all other methods
    require a local authorized human session. No write/device/control methods.
    """
    MAX_RESPONSE = 24 * 1024 * 1024

    def __init__(self, origin: str, token: str, *, core_platform: bool = False,
                 timeout: float = 15.0, allow_loopback_fixture: bool = False):
        u = urlsplit(origin)
        if (u.scheme != "https" and not (allow_loopback_fixture and u.scheme == "http"
                and u.hostname in ("localhost", "127.0.0.1", "::1"))) or not u.hostname:
            raise ValueError("Use a trusted HTTPS origin")
        if u.path not in ("", "/") or u.query or u.fragment or u.username is not None or u.password is not None:
            raise ValueError("Pass only the API origin")
        if not token or len(token) > 512 or any(ord(c) < 33 or ord(c) > 126 for c in token):
            raise ValueError("Invalid credential format")
        if core_platform and not token.startswith("sk_"):
            raise ValueError("Invalid CorePlatform key")
        if not math.isfinite(timeout) or not 0 < timeout <= 30:
            raise ValueError("Timeout must be between 0 and 30 seconds")
        self._origin = origin.rstrip("/")
        self._token = token
        self._core = core_platform
        self._timeout = timeout
        # Explicit HTTPS origin and no automatic redirects or environment proxy.
        self._opener = build_opener(ProxyHandler({}), _NoRedirect())

    def _get(self, path: str, params: dict | None = None, *, asset_read: bool = False) -> dict:
        if self._core and not asset_read:
            raise AxonForgeError("CorePlatform identity is limited to asset list/detail")
        query = "?" + urlencode(params) if params else ""
        request = Request(self._origin + "/api/v1/" + path + query, method="GET", headers={
            "Accept": "application/json",
            "Authorization": ("CorePlatform " if self._core else "Bearer ") + self._token,
        })
        try:
            with self._opener.open(request, timeout=self._timeout) as response:
                if response.headers.get_content_type() != "application/json":
                    raise AxonForgeError("Unexpected response content type")
                payload = response.read(self.MAX_RESPONSE + 1)
                if len(payload) > self.MAX_RESPONSE:
                    raise AxonForgeError("Response exceeds configured size limit")
                result = json.loads(payload)
        except HTTPError as exc:
            code = exc.code
            exc.close()
            raise AxonForgeError(f"API request failed (HTTP {code})", code) from None
        except (URLError, TimeoutError, OSError, ValueError) as exc:
            raise AxonForgeError("API unavailable or invalid JSON response") from None
        if not isinstance(result, dict):
            raise AxonForgeError("Unexpected API response")
        return result

    def assets(self, *, page: int = 1, page_size: int = 25, search: str | None = None,
               status: str | None = None, sort_by: str = "code", descending: bool = False) -> dict:
        params = _page(page, page_size, search)
        if sort_by not in ("code", "name", "status", "createdAt", "updatedAt", "createdBy", "updatedBy", "locationId"):
            raise ValueError("Unsupported asset sort")
        if status is not None:
            if status not in ("planned", "active", "inactive"):
                raise ValueError("Unsupported asset status")
            params["status"] = status
        params.update(sortBy=sort_by, sortDirection="desc" if descending else "asc")
        return self._get("assets", params, asset_read=True)

    def asset(self, asset_id: str | UUID) -> dict:
        return self._get("assets/" + _id(asset_id), asset_read=True)

    def telemetry_export(self, channel_id: str | UUID, start: datetime, end: datetime) -> dict:
        return self._get("observations/export", {"channelId": _id(channel_id), **_range(start, end)})

    def trend(self, channel_id: str | UUID, start: datetime, end: datetime, *, bucket_minutes: int = 15) -> dict:
        if bucket_minutes not in (5, 15, 60):
            raise ValueError("Unsupported bucket size")
        return self._get("observations/trend", {"channelId": _id(channel_id), **_range(start, end), "bucketMinutes": bucket_minutes})

    def asset_handoff(self, asset_id: str | UUID) -> dict:
        return self._get("integrations/handoff/assets/" + _id(asset_id))

    def simulation_capture(self, asset_id: str | UUID, channel_id: str | UUID, start: datetime, end: datetime) -> dict:
        return self._get("integrations/handoff/assets/" + _id(asset_id) + "/capture",
                         {"channelId": _id(channel_id), **_range(start, end)})

    def evidence_integrity(self, kind: str, record_id: str | UUID) -> dict:
        if kind not in ("firmware", "validation"):
            raise ValueError("Unsupported artifact kind")
        return self._get("engineering/" + kind + "/" + _id(record_id) + "/artifact")

    def simvora_capabilities(self) -> dict:
        return self._get("integrations/simvora/capabilities")

    def simvora_catalog(self, *, page: int = 1, page_size: int = 25, search: str | None = None) -> dict:
        return self._get("integrations/simvora/catalog", _page(page, page_size, search))
