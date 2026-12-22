# INT-34–36 — Audit integrity, vision releases and coordinated scheduling

22 December 2026. Builds on INT-31–33 and retains the standalone and optional
CorePlatform architectures, existing account permissions and read-only
equipment boundary.

| Batch | Software changes | Focused validation |
| --- | --- | --- |
| INT-34 | Database append-only guards for security and business audit histories and retained receipts; explicit TRUNCATE protection; least-privilege grants reject excessive effective and column-level permissions. | PostgreSQL migration upgrade, accepted append-only operations, blocked owner rewrites and unprivileged API mutations, seven excessive-role-grant scenarios rejected. |
| INT-35 | Offline qualification of operator-selected model/camera versions using exact approval/evidence digests and held-out thresholds; selected release checks in existing report and camera adapters; monitoring of fresh held-out datasets against frozen or stronger criteria. | Eight added Python tests exercise qualification, consent and evidence binding, fixture refusal, selected report provenance and accuracy degradation. |
| INT-36 | Shared database lease and round-robin cursor for scheduled usage cycles. Completion records safe operational status, enforces shared cooldown, and fences completion of obsolete tokens. Existing receipt-level claims and idempotency remain unchanged. | Two competing PostgreSQL coordinators, shared cooldown, cursor fairness, expiry recovery, stale token rejection, invalid/missing coordinator handling and worker fail-closed checks. |

References: [PostgreSQL deployment](../deployment/postgresql.md),
[vision-model release procedure](vision-model-release.md),
[CorePlatform usage coordination](coreplatform-usage-reconciliation.md).

The schedule uses database time, a five-minute crash-recovery lease and
four-minute cooperative cancellation budget. It uses a stable scope order and
allows at most six distinct workspaces per cycle, three parallel scheduled
workspace operations and five receipt claims per workspace. All participating API
replicas must use the same registry, mapping set and schedule limits. Pause
scheduled delivery on older replicas before the migration and upgrade. Manual
submissions are outside the cycle budget. A stuck process or in-flight provider
request may survive a lease transition; receipt idempotency remains necessary.
An operator can query the last cycle outcome and timestamps without exposing
lease tokens or tenant data through public readiness endpoints.

The existing email and retention workers continue using PostgreSQL row-level
claims; this increment changes the commercial scheduler only.

## Validation

- .NET backend: 212 tests passed against disposable PostgreSQL 17.12.
  The final focused scheduling suite (15 tests) also passed after a test-only
  nullable annotation correction. The counts overlap.
- Restricted PostgreSQL deployment: apply the actual runtime grants to the
  migrated database, execute mutation/privilege probes using the dedicated
  runtime role, and reject seven intentionally excessive grant scenarios.
- Python: 56 integration, 28 QA, 3 desktop, 3 embedded and 28 deployment
  tests passed. Four Docker-dependent deployment tests were skipped.
- Rust: 22 engine/edge tests and 3 embedded fixture tests passed.
- Web: 44 unit tests, TypeScript, ESLint and production build passed.
- Playwright: 23 connected scenarios passed across six cohorts with a
  restricted registry runtime login and separate migration owner.
  The browser suite includes workspace access, roles, CorePlatform,
  Simvora and responsive layout. The separate cross-site SSO fixture passed.
  The role withdrawal and restricted equipment screens capture full-page
  screenshots with actual URLs.

## Acceptance and limitations

Audit protections prevent ordinary mutation and truncation, not malicious
schema changes by privileged database owners, nor false append-only records
from a compromised writer. Independent audit custody and signing are separate
acceptance work. The vision selection manifest is a protected, manually
activated local file, not a signed server-side release registry; the existing
policy-only path remains available. The selected evidence and model/camera
provenance must be independently established for a real site. No physical
camera, benchmark dataset or deployed inference model was used.

This batch did not run Docker containers, actual equipment, live provider
tenants, a multi-node production load test or independent security assessment.
The unchanged desktop Rust build was not repeated after the earlier
missing-libudev dependency issue.
