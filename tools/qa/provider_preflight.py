"""Read-only staging preflight for an already authenticated AxonForge workspace.
No credentials, provider responses, identities or catalog content in output.
"""
import argparse
import datetime as dt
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
    if (parsed.scheme != "https" or not parsed.hostname or parsed.username is not None or parsed.password is not None
            or parsed.port == 0 or parsed.netloc.endswith(":") or "\\" in value or "%" in parsed.netloc
            or parsed.path not in ("", "/") or parsed.query or parsed.fragment
            or any(c.isspace() or ord(c) < 32 for c in value)):
        raise ValueError("Use an explicitly authorized HTTPS staging origin")
    return value.rstrip("/")


def read_token(stream):
    token = stream.read(4097).strip()
    if not re.fullmatch(r"[A-Za-z0-9._~+/=-]{16,4096}", token):
        raise ValueError("Supply a bounded existing session token on stdin")
    return token


def response_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Ambiguous response")
        result[key] = value
    return result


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
                result = json.loads(data.decode("utf-8"), object_pairs_hook=response_object)
                if not isinstance(result, dict):
                    raise ValueError("Expected a response object")
                return result
        except (HTTPError, URLError, TimeoutError, ValueError, OSError, RecursionError):
            # Never expose remote error bodies or request headers.
            raise RuntimeError("Read-only preflight request failed") from None
    return get


def valid_catalog(catalog):
    if not isinstance(catalog, dict):
        return False
    total, items = catalog.get("totalCount"), catalog.get("items")
    return (type(catalog.get("page")) is int and catalog["page"] == 1
            and type(catalog.get("pageSize")) is int and catalog["pageSize"] == 10
            and type(total) is int and total >= 0 and isinstance(items, list)
            and len(items) == min(total, 10)
            and all(isinstance(item, dict) and item.get("sourceKind") == "external-simulation"
                    and isinstance(item.get("id"), str) and item["id"].strip() for item in items))


def reconciliation_path(window):
    start, end = window
    first, last = dt.date.fromisoformat(start), dt.date.fromisoformat(end)
    if (first.isoformat() != start or last.isoformat() != end or first == dt.date.min
            or not 0 <= (last - first).days < 31 or last > dt.datetime.now(dt.timezone.utc).date()):
        raise ValueError("Expected 1–31 inclusive UTC days through today")
    return f"workspace/usage-reconciliation?from={start}&to={end}"


def matched_receipts(report, metric, window):
    # An empty range provides no evidence of successful delivery.
    expected = report.get("expected")
    return (report.get("state") == "matched" and report.get("metricCode") == metric
            and (report.get("from"), report.get("to")) == tuple(window)
            and report.get("invoiceSettlement") == "not-established"
            and type(expected) is int and 1 <= expected <= 10_000
            and all(type(report.get(k)) is int and report[k] == expected
                    for k in ("accepted", "provider", "matched"))
            and all(type(report.get(k)) is int and report[k] == 0
                    for k in ("missing", "unexpected", "conflicts", "pending", "expired")))


def run_checks(get, organization, workspace, feature, *, reconcile=None, require_studio=False):
    ledger = reconciliation_path(reconcile) if reconcile is not None else None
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
    metric = usage.get("metricCode")
    configured = (usage.get("state") == "enabled" and isinstance(metric, str)
                  and bool(re.fullmatch(r"axonforge\.[a-z0-9._-]{1,90}", metric)))
    counts = all(type(usage.get(key)) is int and usage[key] >= 0
                 for key in ("accepted", "pending", "expired", "mappingConflict"))
    report = {
        "schemaVersion": 1,
        "reportKind": "read-only-staging-preflight",
        "workspaceMatched": True,
        "checks": {
            "commercialEntitlement": status.get("state") == "active" and status.get("featureCode") == feature,
            "commercialDirectory": directory.get("state") == "verified",
            "usageDeliveryConfigured": configured,
            "usageWithoutExpiryOrMappingConflict": (configured and counts and usage["expired"] == 0
                                                    and usage["mappingConflict"] == 0),
            "simulationCatalog": valid_catalog(catalog),
            "emailConfigured": (email.get("enabled") is True and isinstance(email.get("sender"), str)
                                and bool(email["sender"].strip()))
        },
        "liveSsoAcceptance": "not-tested",
        "studioLaunchAndImport": "not-tested",
        "usageSubmissionAndBilling": "not-tested",
        "smtpDelivery": "not-tested",
        "physicalAcceptance": "not-established"
    }
    if ledger is not None:
        report["checks"]["usageReconciled"] = configured and matched_receipts(get(ledger), metric, reconcile)
    if require_studio:
        report["checks"]["studioCapabilities"] = (
            report["checks"]["simulationCatalog"] and sim.get("sourceKind") == "external-simulation"
            and sim.get("launchEnabled") is True and sim.get("resultExchangeEnabled") is True)
    return report


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--origin", required=True)
    p.add_argument("--organization", required=True, type=uuid.UUID)
    p.add_argument("--workspace", required=True, type=uuid.UUID)
    p.add_argument("--feature", required=True)
    p.add_argument("--reconcile", nargs=2, metavar=("FROM", "TO"),
                   help="Require nonempty matching usage receipts for 1–31 inclusive UTC days (YYYY-MM-DD)")
    p.add_argument("--require-studio", action="store_true",
                   help="Check advertised Studio launch and result exchange capabilities alongside the catalog")
    args = p.parse_args()
    try:
        if not re.fullmatch(r"axonforge\.[A-Za-z0-9._-]{1,110}", args.feature):
            raise ValueError("Invalid feature code")
        result = run_checks(client(origin(args.origin), read_token(sys.stdin)),
                            str(args.organization), str(args.workspace), args.feature,
                            reconcile=args.reconcile, require_studio=args.require_studio)
        print(json.dumps(result, indent=2))
        return 0 if all(result["checks"].values()) else 1
    except (ValueError, RuntimeError):
        print("Preflight rejected or unavailable; verify authorized origin, scope and service configuration.", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
