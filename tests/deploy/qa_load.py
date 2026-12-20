"""Disposable Compose acceptance: two isolated tenants and bounded HTTP load.

Only invoked by the isolated compose-smoke harness. No production URL input,
credentials in output, network discovery, or equipment calls.
"""
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import json
import math
import os
from pathlib import Path
import sys
import time
from urllib.error import HTTPError
from urllib.request import HTTPRedirectHandler, Request, build_opener

ORIGIN = "http://127.0.0.1:5080"
PREFIX = "/api/v1/"
MAX_RESPONSE = 2 * 1024 * 1024
WORKERS, REQUESTS = 12, 480


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def request(route, token=None, data=None, expected=200):
    headers = {"Accept": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if data is not None:
        headers["Content-Type"] = "application/json"
    req = Request(ORIGIN + PREFIX + route, headers=headers,
                  data=None if data is None else json.dumps(data).encode())
    try:
        response = build_opener(NoRedirect).open(req, timeout=10)
    except HTTPError as exc:
        response = exc
    with response:
        if response.status != expected:
            raise RuntimeError(f"Unexpected HTTP {response.status} for {req.method} {route.split('?')[0]}")
        if response.headers.get("Cache-Control") != "no-store":
            raise RuntimeError("No-store response header missing")
        if response.headers.get("X-Content-Type-Options") != "nosniff":
            raise RuntimeError("Content type protection missing")
        if "frame-ancestors 'none'" not in response.headers.get("Content-Security-Policy", ""):
            raise RuntimeError("Frame ancestor restriction missing")
        body = response.read(MAX_RESPONSE + 1)
        if len(body) > MAX_RESPONSE:
            raise RuntimeError("HTTP response exceeded fixture limit")
        return json.loads(body) if body and expected in (200, 201) else None


def seed(token, prefix, count):
    site = request("workspace/sites", token, {"code": prefix, "name": "Synthetic site " + prefix}, 201)
    ids = []
    for i in range(count):
        a = request("assets", token, {"siteId": site["id"], "code": f"{prefix}-{i:04}",
                                      "name": f"Synthetic asset {prefix}-{i:04}", "status": "planned"}, 201)
        ids.append(a["id"])
    profile = request("equipment-profiles", token, {"assetId": ids[0], "revision": 1,
        "name": prefix, "manufacturer": "Fixture", "model": "Synthetic", "documentReference": "QA"}, 201)
    request(f"equipment-profiles/{profile['id']}/approve", token,
            {"version": profile["version"], "approvalReference": "QA fixture"})
    project = request("engineering/project", token, {"profileId": profile["id"],
        "data": {"code": prefix, "name": "Synthetic pilot", "reference": "QA",
                 "detail": "Disposable synthetic records", "category": "general"}}, 201)
    return ids, project["id"]


def quantile(sorted_values, fraction):
    return round(sorted_values[max(0, math.ceil(len(sorted_values) * fraction) - 1)], 2)


def main():
    if os.environ.get("CI") != "true" or not os.environ.get("COMPOSE_PROJECT_NAME", "").startswith("axonforge_smoke_"):
        raise SystemExit("Only run inside the disposable Compose harness")
    # Tokens are sent over stdin by the fixture harness, not process arguments.
    credentials = json.load(sys.stdin)
    a, b = credentials["a"], credentials["b"]
    if not all(isinstance(t, str) and 16 <= len(t) <= 4096 for t in (a, b)) or a == b:
        raise SystemExit("Invalid fixture tokens")
    assets_a, project_a = seed(a, "QA-A", 120)
    assets_b, project_b = seed(b, "QA-B", 40)
    cohorts = [(a, assets_a, project_a, project_b), (b, assets_b, project_b, project_a)]
    request("assets", expected=401)
    request("assets?pageSize=1000", a, expected=400)
    # The main lists must be ordered across all pages and contain only tenant rows.
    for token, ids, own, foreign in cohorts:
        fetched = []
        for page in range(1, (len(ids) + 24) // 25 + 1):
            result = request(f"assets?page={page}&pageSize=25&sortBy=code&sortDirection=asc", token)
            assert result["totalCount"] == len(ids)
            fetched.extend(x["id"] for x in result["items"])
        assert fetched == ids
        request(f"engineering/project/{foreign}/pilot-evidence", token, expected=404)

    def read_one(i):
        token, ids, own, foreign = cohorts[i % 2]
        started = time.perf_counter()
        match (i // 2) % 4:
            case 0:
                result = request("assets?page=1&pageSize=25&sortBy=code&sortDirection=asc", token)
                assert result["totalCount"] == len(ids)
                assert [x["id"] for x in result["items"]] == ids[:25]
            case 1:
                result = request(f"assets/{ids[i % len(ids)]}", token)
                assert result["id"] == ids[i % len(ids)]
            case 2:
                report = request(f"engineering/project/{own}/pilot-evidence", token)
                assert report["projectId"] == own and report["physicalAcceptance"] == "not-established-by-report"
            case 3:
                request(f"engineering/project/{foreign}/pilot-evidence", token, expected=404)
        return (time.perf_counter() - started) * 1000

    start = time.perf_counter()
    with ThreadPoolExecutor(max_workers=WORKERS) as pool:
        latencies = sorted(pool.map(read_one, range(REQUESTS)))
    elapsed = time.perf_counter() - start
    report = {
        "schemaVersion": 1, "candidateCommit": os.environ.get("GITHUB_SHA", "local-fixture"),
        "environment": "disposable-compose", "generatedAt": datetime.now(timezone.utc).isoformat(),
        "tenantCounts": [len(assets_a), len(assets_b)], "requests": REQUESTS,
        "workers": WORKERS, "unexpectedResponses": 0, "scopeChecksPassed": True,
        "latencyMs": {"p50": quantile(latencies, 0.50), "p95": quantile(latencies, 0.95),
                      "p99": quantile(latencies, 0.99), "max": round(latencies[-1], 2)},
        "requestsPerSecond": round(REQUESTS / elapsed, 2),
        "fixtureP95BudgetMs": 1500, "fixtureMaximumBudgetMs": 10000,
        "productionCapacity": "not-established"
    }
    print(json.dumps(report, indent=2))
    out = Path(os.environ.get("AXONFORGE_QA_OUT", "/tmp/axonforge-qa-load.json"))
    out.write_text(json.dumps(report, indent=2) + "\n")
    if report["latencyMs"]["p95"] > 1500 or report["latencyMs"]["max"] > 10000:
        raise SystemExit("Disposable fixture exceeded latency budget")


if __name__ == "__main__":
    main()
