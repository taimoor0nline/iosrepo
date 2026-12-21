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
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener

ORIGIN = "http://127.0.0.1:5080"
PREFIX = "/api/v1/"
MAX_RESPONSE = 2 * 1024 * 1024
WORKERS, REQUESTS = 12, 480
P95_BUDGET_MS, MAX_BUDGET_MS = 1500, 10000
OPERATIONS = ("assets", "asset", "pilot-evidence", "foreign-pilot", "fleet", "capacity")


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def request(route, token=None, data=None, expected=200):
    headers = {"Accept": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if data is not None:
        headers["Content-Type"] = "application/json"
    req = Request(ORIGIN + PREFIX + route, headers=headers,
                  data=None if data is None else json.dumps(data).encode())
    try:
        response = build_opener(ProxyHandler({}), NoRedirect).open(req, timeout=10)
    except HTTPError as exc:
        response = exc
    with response:
        if response.status != expected:
            raise RuntimeError(f"Unexpected HTTP {response.status} for {req.get_method()} {route.split('?')[0]}")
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
    request("engineering/test-case", token, {"projectId": project["id"],
        "data": {"code": prefix + "-CASE", "name": "Synthetic case", "reference": "QA",
                 "detail": "Disposable software fixture", "category": "sil"}}, 201)
    return ids, project["id"]


def quantile(sorted_values, fraction):
    return sorted_values[max(0, math.ceil(len(sorted_values) * fraction) - 1)]


def timings(values):
    values = sorted(values)
    return {"p50": quantile(values, 0.50), "p95": quantile(values, 0.95),
            "p99": quantile(values, 0.99), "max": values[-1]}


def summarize(samples):
    groups, all_values = {}, []
    for operation, tenant, elapsed in samples:
        if not math.isfinite(elapsed) or elapsed < 0:
            raise ValueError("Invalid elapsed time")
        groups.setdefault(f"{operation}:{tenant}", []).append(elapsed)
        all_values.append(elapsed)
    if not all_values:
        raise ValueError("Missing load samples")

    def rounded(stats):
        return {key: round(value, 2) for key, value in stats.items()}

    def exceeded(stats):
        return stats["p95"] > P95_BUDGET_MS or stats["max"] > MAX_BUDGET_MS

    overall = timings(all_values)
    breakdown, over_budget = {}, []
    for key, values in sorted(groups.items()):
        stats = timings(values)
        if exceeded(stats):
            over_budget.append(key)
        breakdown[key] = {"requests": len(values), "latencyMs": rounded(stats)}
    return {"latencyMs": rounded(overall), "byOperationAndTenant": breakdown,
            "overBudget": over_budget, "fixtureBudgetPassed": not over_budget and not exceeded(overall)}


def measure(a, b):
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
            require(result["totalCount"] == len(ids), "Asset total mismatch")
            fetched.extend(x["id"] for x in result["items"])
        require(fetched == ids, "Asset scope or ordering mismatch")
        request(f"engineering/project/{foreign}/pilot-evidence", token, expected=404)

    def read_one(i):
        tenant = i % len(cohorts)
        token, ids, own, foreign = cohorts[tenant]
        operation = OPERATIONS[(i // len(cohorts)) % len(OPERATIONS)]
        started = time.perf_counter()
        match operation:
            case "assets" | "fleet":
                result = request(operation + "?page=1&pageSize=25&sortBy=code&sortDirection=asc", token)
                require(result["totalCount"] == len(ids), "Scope total mismatch")
                rows = result["items"]
                require([x["id"] for x in rows] == ids[:25], "Page scope or ordering mismatch")
                if operation == "fleet":
                    require([row["retrofitProjects"] for row in rows] == [1] + [0] * 24,
                            "Fleet project scope mismatch")
                    require(all(row["approvedChannels"] == 0 and row["dataStatus"] == "no-data" for row in rows),
                            "Unexpected fleet telemetry")
            case "asset":
                result = request(f"assets/{ids[i % len(ids)]}", token)
                require(result["id"] == ids[i % len(ids)], "Asset scope mismatch")
            case "pilot-evidence":
                report = request(f"engineering/project/{own}/pilot-evidence", token)
                require(report["projectId"] == own and report["physicalAcceptance"] == "not-established-by-report",
                        "Pilot scope or acceptance mismatch")
                coverage = report["caseCoverage"]
                require(len(coverage) == 1 and coverage[0]["category"] == "sil" and coverage[0]["draft"] == 1,
                        "Pilot test case coverage mismatch")
            case "foreign-pilot":
                request(f"engineering/project/{foreign}/pilot-evidence", token, expected=404)
            case "capacity":
                result = request("telemetry-retention/capacity", token)
                require(result["approvedChannels"] == result["fixtureReceived"] == result["measuredReceived"] == 0,
                        "Unexpected telemetry capacity")
            case _:
                raise RuntimeError("Unknown fixture operation")
        return operation, "AB"[tenant], (time.perf_counter() - started) * 1000

    start = time.perf_counter()
    with ThreadPoolExecutor(max_workers=WORKERS) as pool:
        samples = list(pool.map(read_one, range(REQUESTS)))
    elapsed = time.perf_counter() - start
    summary = summarize(samples)
    groups = summary["byOperationAndTenant"]
    require(len(groups) == len(OPERATIONS) * len(cohorts) and
            all(group["requests"] * len(groups) == REQUESTS for group in groups.values()),
            "Incomplete workload coverage")
    return {
        "tenantCounts": [len(assets_a), len(assets_b)], "requests": REQUESTS,
        "workers": WORKERS, "unexpectedResponses": 0, "scopeChecksPassed": True,
        **summary,
        "requestsPerSecond": round(REQUESTS / elapsed, 2),
        "fixtureP95BudgetMs": P95_BUDGET_MS, "fixtureMaximumBudgetMs": MAX_BUDGET_MS,
        "productionCapacity": "not-established"
    }


def main():
    if os.environ.get("CI") != "true" or not os.environ.get("COMPOSE_PROJECT_NAME", "").startswith("axonforge_smoke_"):
        raise SystemExit("Only run inside the disposable Compose harness")
    # Tokens are sent over stdin by the fixture harness, not process arguments.
    credentials = json.load(sys.stdin)
    a, b = credentials["a"], credentials["b"]
    if not all(isinstance(t, str) and 16 <= len(t) <= 4096 for t in (a, b)) or a == b:
        raise SystemExit("Invalid fixture tokens")
    result = measure(a, b)
    report = {
        "schemaVersion": 1, "candidateCommit": os.environ.get("GITHUB_SHA", "local-fixture"),
        "environment": "disposable-compose", "generatedAt": datetime.now(timezone.utc).isoformat(),
        **result
    }
    print(json.dumps(report, indent=2))
    out = Path(os.environ.get("AXONFORGE_QA_OUT", "/tmp/axonforge-qa-load.json"))
    out.write_text(json.dumps(report, indent=2) + "\n")
    if not report["fixtureBudgetPassed"]:
        raise SystemExit("Disposable fixture exceeded latency budget")


if __name__ == "__main__":
    main()
