# INT-43–45 — Configuration recovery and workspace operational review

22 December 2026. The changes extend existing managed gateway releases,
Operations and platform organization administration. No parallel simulation,
identity service, billing engine or hardware command path is introduced.

## INT-43 — Controlled configuration rollback

- Compare a historical acknowledged lease with the current release in the
  existing Gateway releases register. Require fresh site approval reference.
- Issue a new monotonic release with the historical lease duration (1, 6 or
  24 hours), recorded source release ID and new signed device payload.
- Require current gateway version, latest release ID, same active enrollment
  generation, historical acknowledgement and identical source lease value.
  Reject stale, unacknowledged, foreign or cross-generation sources. Do not
  replay old signed payloads, restore old credentials or extend an old expiry.
- The database retains immutable provenance with a scope/gateway/generation
  foreign key. Rollback changes only read-only lease validity, not OEM mapping,
  deployment secrets, firmware or safety configuration. No physical actuation.

## INT-44 — Workspace operational observability

The existing Operations page shows a real scoped gateway inventory from the
registry: registered, pending, active, revoked, recent, stale/unseen and recent
reported degradation. The 90-second communication window matches Fleet.
Future timestamps are excluded. Provider, usage, retention and alerts remain
in their existing components. Unknown or failed reads are not reported healthy.
Only authorized human workspace administrators can access the new endpoint.
A heartbeat is communication evidence, not an equipment safety assessment.
Central scraping, tracing, availability SLOs and capacity validation remain
production infrastructure work.

## INT-45 — Organization catalog and lifecycle review

The existing Organizations workspace detail dialog supports a JSON export for
one selected organization. Only the host-pinned platform administrator with
current verified authority can export; ordinary workspace administrators,
partner/service actors and switched sessions are not granted this operation.
The export is a repeatable-read catalog snapshot, with schema version,
organization and workspace IDs/names/versions/timestamps, enabled account and
active gateway counts, capped at 500 workspaces. An audit event records the
organization target. It contains no credentials or account identities. Export
fails rather than returning a partial catalog. This is a lifecycle review aid,
not a full customer data export, backup, suspension or destructive offboarding
workflow. Retention policy and customer-specific portability remain separate.

## Deployment

Apply migration 20261222001300 as the migration owner before upgrading API
replicas. Reapply the existing runtime grants; no expanded table privileges
are required. The migration refuses downgrade when rollback provenance exists.
Existing unmanaged and managed configuration issuance remains supported.

## Software verification

- 228/228 .NET tests against disposable UTF-8 PostgreSQL 17.11; the
  regression covered actual heartbeat, scope isolation, stale and wrong-source
  rollback rejection, new sequence and previous-generation rejection,
  and platform catalog export authorization and audit.
- 28/28 connected Playwright scenarios on the production standalone Next.js
  build with a restricted registry runtime role and separate migration owner.
  The suite includes the enabled alert worker and local CorePlatform and
  Simvora contract fixtures, platform administration and workspace switching.
- 48/48 web unit tests, TypeScript, ESLint and both production build modes passed.
- 123 Python tests passed; four Docker-dependent tests skipped.
- All 49 migrations applied in a disposable database; existing actual SQL
  runtime permission probes passed, including write denial for rollback
  provenance and allowed insertion under the restricted role.
- The initial full backend run used an incorrectly initialized SQL_ASCII
  fixture and failed the existing Arabic OEM registry test. Reinitializing
  PostgreSQL with UTF-8 resolved the fixture issue; the entire suite passed.

Docker, full backup/restore, Rust compilation (no native changes), live
customer providers, hardware, certificate/signing custody, independent
security review and production-scale acceptance were not repeated.
