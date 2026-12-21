# INT-22: dependency scan release gate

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
