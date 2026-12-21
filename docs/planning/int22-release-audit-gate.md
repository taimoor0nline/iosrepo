# INT-22 API abuse controls and dependency evidence

## API request limits

The API applies fixed one-minute budgets after authorization. Each replica counts requests by the verified organization, workspace, actor and operation. Opening another session or changing record IDs, query strings or forwarding headers does not reset the actor's budget.

| Environment variable | Default | Operations |
| --- | ---: | --- |
| `ApiRateLimits__ReadsPerMinute` | 600 | Ordinary reads |
| `ApiRateLimits__WritesPerMinute` | 240 | Ordinary writes, including pilot transitions |
| `ApiRateLimits__ReportsPerMinute` | 180 | GET fleet, retention capacity and previews, pilot workflow, evidence, handover, artifacts, recordings, exports, trends and capture usage |
| `ApiRateLimits__ProviderCallsPerMinute` | 60 | Integration routes, commercial and usage delivery status, forward kinematics |

All values must be integers from 1 through 100000. Separate IP limits still protect sign-in, recovery, federation, edge and commercial sync. Health, logout and session revocation remain available when actor budgets are exhausted. On HTTP 429 wait at least the `Retry-After` seconds returned by the API or web gateway. Each replica keeps its own in-memory counters. Plan aggregate ingress limits separately when scaling out.

The web gateway accepts UTF-8 JSON or problem details from the API. It limits
the decoded response to 16 KiB for login and 32 MiB for other routes,
including telemetry exports. It checks the local token format and expiration
before setting the session cookie. Unexpected upstream content is withheld.

## Dependency scan release gate

Normal CI stores raw audit outputs; its success establishes that checks ran, not that the dependency graph is cleared. Before commercial release, download the three exact candidate workflow artifacts and run:

```sh
python3 tools/qa/release_audit.py \
  --rust rust-advisory-evidence.zip \
  --npm npm-dependency-evidence.zip \
  --nuget nuget-dependency-evidence.zip \
  --repository taimoor0nline/iosrepo --commit <checked-out-sha> \
  --run-id <workflow-run-id> --run-attempt <attempt-number>
```

Nonzero exit means blocked: missing, malformed or incomplete evidence, excluded Rust advisories/targets, scan diagnostics, warnings, findings, or scan failure. Each scan bundle records the checked-out commit, repository, run ID, attempt and scope. Missing or mismatched candidate stamps, including mixed rerun attempts, block the gate. Report hashes bind the reviewed archive bytes. Obtain all three original archives from the trusted workflow attempt and verify their origin independently; the stamp is not a signature. A full rerun is needed if an earlier attempt cannot supply all three artifacts. A zero exit establishes only that the supported scanner outputs have no findings; it does not authorize release, establish penetration/security approval, or determine distribution license obligations. Preserve original notices and obtain independent security/license disposition for applicable third-party code, containers and tools.

The INT-08 candidate workflow on 2026-12-21 reports eight RustSec findings in each shared dependency graph, plus unmaintained-dependency warnings. No npm/NuGet vulnerability findings appear in those respective scanner outputs. The graphs must be remediated and re-audited before release. The gate intentionally does not introduce implicit waivers or treat fixture CI success as commercial release clearance.

The maintained-runtime candidate replaces Chrono with Jiff UTC timestamps and upgrades the existing eframe desktop GUI to 0.38.1. It preserves the prior serialized observation timestamp precision for queue and archive recovery, and does not add physical control. Candidate lockfiles no longer contain the previously flagged versions; confirm current full RustSec output before release.

The gate scans and hashes one snapshot of each archive. It rejects duplicate JSON properties, inconclusive diagnostics, incomplete npm or NuGet inventories, missing version data and mismatched scan counts. The npm inventory check counts distinct resolved name and version pairs throughout the dependency tree, allowing empty nested entries for unsupported optional platforms. The archive limit is 16 MiB with at most 64 stored or deflated entries.

## Verify Cargo notice bundles

From a clean checkout of the candidate, resolve the locked source trees and compare each supplied notice ZIP with the fresh package metadata and original files.

```sh
cargo metadata --locked --manifest-path native/Cargo.toml --format-version 1 > rust-dependencies.json
python3 tools/qa/license_inventory.py --metadata rust-dependencies.json --verify rust-third-party-notices.zip
cargo metadata --locked --manifest-path native/desktop-agent/Cargo.toml --features gui --format-version 1 > desktop-dependencies.json
python3 tools/qa/license_inventory.py --metadata desktop-dependencies.json --verify desktop-third-party-notices.zip
```

Verification compares every notice byte and the inventory, including package source, version, license expression and SHA-256. Missing, extra, duplicate or modified entries fail verification. Explicitly declared Cargo license files must be readable, nonempty and contained in the package. Case-colliding notice paths are rejected for portability. Review `missingNoticeFiles` and `missingLicenseExpression` in each inventory even after a match. Matching bundles establish reproducibility only. Distribution still requires license review.
