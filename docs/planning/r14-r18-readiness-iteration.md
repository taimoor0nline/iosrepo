# R14–R18: deployment, pilot documentation and virtual operating-authority rehearsal

## R14 — deployment/recovery checks

The CI-only Compose smoke job exercises the actual Dockerfiles with individually generated disposable database secrets, separate project and volumes, startup migration, live/readiness responses, unauthenticated denial, API/browser headers, non-root application/engine image users, capability removal and no host-published database/engine ports. It backs up a freshly migrated fixture database, restores a separate target, checks the sentinel row and migration history, and verifies that an existing or production-named target is rejected. Cleanup drops only the isolated Compose project/volumes. The production backup helper refuses non-private, unowned or symlink destination directories; restore uses a single transaction and does not overwrite any existing database. Node 24 matches CI.

Run `CI=true bash tests/deploy/compose-smoke.sh` only on a disposable Docker host with free loopback ports 3000/5080. It is not a production deployment command. Production host DNS/TLS/proxy and secret custody, actual platform installer/rollback, dependency release pinning and full security/vulnerability review remain external acceptance. Backup data is private but not encrypted by the script; protect and encrypt according to deployment policy.

## R15 — documentation and evidence report

Retrofit project view → Pilot documentation evidence → Export report. The versioned API reads the exact scoped project/profile revision in a repeatable-read database transaction. Checklist categories show separate reviewed-pass, reviewed-other, draft and retired counts. Validation records are grouped by category, *reported* source, lifecycle and outcome. No absence of records is a pass; no aggregation treats fixture, external simulation or externally reported inspection as measured evidence. A report always has `physicalAcceptance: not-established-by-report`. A document review is not independent physical testing.

## R16 — engineering and risk-review records

The existing inspection/commissioning register now supports owner authorization, OEM interface review, hazard assessment, isolation plan, protective-function review, operator qualification and site security review. These are documentation categories, not technical safety certifications. Every record requires a project with approved profile revision, report date, document reference, details and reported outcome. A different internal administrator from both the creator and last editor must review these categories. PostgreSQL additionally blocks direct self-review transitions. This is a two-account workflow control, not proof of qualified engineering authority or valid OEM/owner approval. An authorized qualified professional must still evaluate the actual equipment-specific documents and independent protective systems.

## R17/R18 — software-only rehearsal

From the project row menu, select Run virtual rehearsal. Choose one of five fixed synthetic exercises: authority handover, duplicate/stale/out-of-order input, lease expiry, link loss or local authority withdrawal. Synthetic actors/ticks and abstract decision strings are used; input carries no actuator values, addresses, protocol registers or equipment identifiers. The evaluator is a deterministic application-layer fixture, not a safety controller, physical adapter or numerical simulation. It has no external network, device I/O, real lease, or machine command endpoint. The returned steps compare expected against actual decisions.

An authorized internal administrator must select an existing project with current version and approved profile. The server generates an exact JSON manifest, computes SHA-256 and atomically records a draft SIL validation record with fixture provenance and immutable stored artifact. Duplicate evidence code conflicts. The result UI exposes the actual decisions; the existing validation grid supports review and verified original-byte download. A fixture pass only demonstrates this abstract test implementation. Independent OEM-approved command adapters, real authorization/lease semantics, selected equipment, actual safe-stop verification, supervised bench commissioning and remote operation remain blocked pending equipment-specific design and verification. No physical control path was introduced.

## Verification

The CI job and integration tests exercise service boundaries, migration, independent review, scoped evidence reports, virtual fixture evaluation, stored artifact and operator UI. Do not mark deployment, engineering, site or physical acceptance complete merely from fixture tests. The [release acceptance plan](r15-acceptance-plan.md) remains authoritative for final release gates.
