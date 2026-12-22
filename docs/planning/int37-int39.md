# INT-37–39 — Shared request limits, vision release governance and signed audit

22 December 2026. The existing standalone and optional CorePlatform modes,
workspace permission model, and read-only equipment safety boundary remain.

| Batch | Software delivered |
| --- | --- |
| INT-37 | PostgreSQL-coordinated request quotas across API replicas, separated by IP request lane or scoped actor and operation class; explicit retry responses, fail-closed enforcement and bounded expiry cleanup. |
| INT-38 | Central scoped vision release register with independent human review, immutable submitted evidence, optimistic concurrency, atomic activation, supersession, rollback, revocation, audited transitions and exact active selection export. |
| INT-39 | Workspace-scoped signed audit snapshots, independent public-key verification and an administrator-only recovery review of current provider, usage and retention evidence. |

See [rate limiting and release controls](int22-release-audit-gate.md),
[vision release procedure](vision-model-release.md) and
[audit signing and provider recovery](audit-export-provider-recovery.md).

Deploy migrations 00800–01000 with the migration owner, then apply the updated
runtime grants and verify deployment readiness before replacing every API
replica. All participating replicas must use identical configured rate limits,
a common registry and consistent proxy trust settings. The shared rate store
does not replace ingress-level volumetric controls; monitor its size and
database availability. Browser-proxied and NAT traffic can share IP budgets.

The vision register governs selection metadata, not a live model deployment.
Site operators must independently validate model and dataset provenance,
perform controlled installation and withdraw obsolete downloaded copies.
Central revocation does not remotely delete local files. The existing
policy-only option remains available. Signed audit exports establish snapshot
integrity relative to a separately trusted key, not completeness of the
underlying event store. Archive and rotate trusted public keys independently.
Provider recovery indicators are on-demand, not a notification or automatic
paging system.

Customer hardware, live provider credentials and ledgers, real camera/model
accuracy, production containers and load, security/license assessment, and
trusted deployment signing remain independent acceptance activities.

## Validation

- .NET: 224 tests passed against disposable PostgreSQL 17.12, including
  independent API hosts, scoped vision lifecycle, and signed audit snapshots.
- Migration-owner and restricted runtime role checks passed, including SQL
  mutation probes and nine intentionally excessive grant scenarios.
- Python: 119 tests passed (56 integration, 29 QA, 3 desktop, 3 embedded,
  28 deployment); four Docker-dependent tests skipped.
- Rust: 22 native engine/edge and 3 embedded fixture tests passed.
- Web: 45 unit tests, TypeScript, ESLint and production build passed.
- Separate cross-site PKCE SSO browser fixture passed.
- Playwright: all 25 connected scenarios passed against the production-built
  web application and restricted PostgreSQL runtime login. New coverage includes
  the full governed vision release lifecycle and independent signature and
  tamper verification of the downloaded audit export. Role tests deny both
  protected modules to a reader, and responsive layout passed at all four widths.

The unchanged desktop Rust GUI was not rebuilt following the prior environment's
missing system libudev dependency. Docker was unavailable.
