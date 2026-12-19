# R01 repository audit evidence

Reviewed 2026-12-20.

- Main baseline: [1f119cc732a471759c894362a893d2a3dca176a4](https://github.com/taimoor0nline/iosrepo/commit/1f119cc732a471759c894362a893d2a3dca176a4). The tree includes Rust HTTP planar kinematics, ASP.NET Core API, unit tests and CI; no frontend, persistence, identity or hardware driver.
- [Prior roadmap branch](https://github.com/taimoor0nline/iosrepo/tree/docs/kinetvora-roadmap) contains the earlier 30 detailed milestones, not merged into main. Reconciled into 15 batch MMP with explicit deferred extensions and traceability in the new roadmap. The unrelated legacy dev branch was not modified.
- [Baseline CI run](https://github.com/taimoor0nline/iosrepo/actions/runs/50532805738) reported success on the exact baseline for cargo test and dotnet test. These are prototype tests only (not hardware, PostgreSQL, frontend or security validation).
- [CorePlatform README](https://github.com/taimoor0nline/coreplatform/blob/main/README.md) describes per-product deployment, external product application RBAC, PostgreSQL and Next.js/React/Tailwind 4. Integration boundaries and exact compatibility verification remain R05/R13.
- Current working environment lacks Rust and .NET SDKs; no local re-run of the baseline tests performed. Existing automation retained. This batch changes documentation and repository development rules, not runtime code.
- [Upstream and hardware candidate inventory](../hardware/provenance.md) records 11 repository snapshots/SPDX metadata and candidate BOM; detailed asset rights, dependency resolution and physical hardware evidence are outstanding release/commissioning gates.

R01 deliverables: architecture/scope, repository baseline evidence, chart of 15 batches, cross-module UI/data grid/icon/date range rules, list/persistence/audit contract, and reference inventory. Review the documented choices; do not claim actual implementation of R02–R15.

## Scope revision

The industrial retrofit scope supersedes the original 15-batch robotics-only MMP. The historic baseline audit and CI results above remain evidence only for that earlier revision. See the [revised roadmap](../ROADMAP.md) and [industrial retrofit scope](industrial-retrofit-scope.md). Private related-repository source findings are kept outside this public repository. The revised plan does not implement or validate an industrial driver or equipment.
