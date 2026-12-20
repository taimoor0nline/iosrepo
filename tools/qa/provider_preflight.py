"""Read-only staging preflight for an already authenticated AxonForge workspace.
No credentials, provider responses, identities or catalog content in output.
"""
import argparse
import json
import re
import sys
from urllib.parse import urlsplit
from urllib.request import Request, HTTPSHandler, HTTPRedirectHandler, ProxyHandler, build_opener
from urllib.error import HTTPError, URLError
import ssl
import uuid


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def origin(value):
    parsed = urlsplit(value)
    if (parsed.scheme != "https" or not parsed.hostname or parsed.username or parsed.password
            or parsed.path not in ("", "/") or parsed.query or parsed.fragment
            or any(c.isspace() or ord(c) < 32 for c in value)):
        raise ValueError("Use an explicitly authorized HTTPS staging origin")
    return value.rstrip("/")


def read_token(stream):
    token = stream.read(4097).strip()
    if not re.fullmatch(r"[A-Za-z0-9._~+/=-]{16,4096}", token):
        raise ValueError("Supply a bounded existing session token on stdin")
    return token


def client(base, token):
    # No proxy environment, redirects, browser cookies, or TLS bypass.
    opener = build_opener(ProxyHandler({}), HTTPSHandler(context=ssl.create_default_context()), NoRedirect())
    def get(path):
        req = Request(base + "/api/v1/" + path,
                      headers={"Authorization": "Bearer " + token, "Accept": "application/json"})
        try:
            with opener.open(req, timeout=10) as response:
                if response.status != 200 or response.headers.get_content_type() != "application/json":
                    raise ValueError("Unexpected response")
                data = response.read(1024 * 1024 + 1)
                if len(data) > 1024 * 1024:
                    raise ValueError("Response exceeds limit")
                result = json.loads(data)
                if not isinstance(result, dict):
                    raise ValueError("Expected a response object")
                return result
        except (HTTPError, URLError, TimeoutError, ValueError, OSError) as exc:
            # Never expose remote error bodies or request headers.
            raise RuntimeError("Read-only preflight request failed") from None
    return get


def run_checks(get, organization, workspace, feature):
    context = get("workspace/context")
    if (context.get("organizationId") != organization or context.get("workspaceId") != workspace):
        raise ValueError("Session does not match the authorized staging workspace")
    status = get("workspace/commercial-status")
    directory = get("workspace/commercial-directory")
    usage = get("workspace/usage-delivery")
    sim = get("integrations/simvora/capabilities")
    # Only request a catalog page when the provider actually grants access.
    catalog = get("integrations/simvora/catalog?page=1&pageSize=10") if sim.get("catalogEnabled") is True and sim.get("state") == "available" else None
    email = get("email/settings")
    return {
        "schemaVersion": 1,
        "reportKind": "read-only-staging-preflight",
        "workspaceMatched": True,
        "checks": {
            "commercialEntitlement": status.get("state") == "active" and status.get("featureCode") == feature,
            "commercialDirectory": directory.get("state") == "verified",
            "usageDeliveryConfigured": usage.get("state") == "enabled",
            "simulationCatalog": bool(catalog is not None and isinstance(catalog.get("items"), list)
                                      and catalog.get("page") == 1 and catalog.get("pageSize") == 10),
            "emailConfigured": email.get("enabled") is True and bool(email.get("sender"))
        },
        "liveSsoAcceptance": "not-tested",
        "usageSubmissionAndBilling": "not-tested",
        "smtpDelivery": "not-tested",
        "physicalAcceptance": "not-established"
    }


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--origin", required=True)
    p.add_argument("--organization", required=True, type=uuid.UUID)
    p.add_argument("--workspace", required=True, type=uuid.UUID)
    p.add_argument("--feature", required=True)
    args = p.parse_args()
    try:
        if not re.fullmatch(r"axonforge\.[A-Za-z0-9._-]{1,110}", args.feature):
            raise ValueError("Invalid feature code")
        result = run_checks(client(origin(args.origin), read_token(sys.stdin)),
                            str(args.organization), str(args.workspace), args.feature)
        print(json.dumps(result, indent=2))
        return 0 if all(result["checks"].values()) else 1
    except (ValueError, RuntimeError):
        print("Preflight rejected or unavailable; verify authorized origin, scope and service configuration.", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
