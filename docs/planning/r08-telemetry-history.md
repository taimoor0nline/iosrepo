# R08 — durable telemetry foundation

Device-only ingestion accepts a batch of 1–10 observations, limited by the
existing 4 KiB and edge rate limits. Every observation must match a currently
approved mapping assigned to the authenticated gateway and its approved revision.
A locked credential prevents revocation races; channel locks acquired in a
deterministic order serialize concurrent batches. The complete batch commits
or rolls back. An exact retry is counted as a duplicate; different data using
an existing channel/generation/sequence conflicts. Distinct observations closer
than the configured interval conflict, even when delivered out of order.
Observation time requires explicit UTC and is normalized to PostgreSQL's
microsecond precision. The server records receipt time, requires finite numeric
values and explicit quality, and accepts delayed observations up to seven days
and future clock skew up to five minutes.

History derives source kind, unit, protocol, site, gateway and asset from the
immutable mapping whose approved revision is retained even after retirement.
The scope comes from the verified human registry.read identity; partner and
service access is intentionally denied until an explicit grant contract exists.
Read-only history has pagination, search, sorting, quality and observed-date
range filters in the shared grid. No general-purpose device writes or browser
proxy to the ingest route.

This is a partial software candidate: bounded ingest, durable persistence,
idempotency, and history are implemented. Offline agent spool, disk pressure,
configurable retention, export, recording/replay tooling, throughput/load
benchmarks and protocol/hardware measurements still require implementation or
validation. No physical measurements or device commissioning are claimed.

## Local verification

The acceptance test first failed against the missing ingest endpoint and then
passed on PostgreSQL. The expanded test checks exact retries, conflicting
payloads, out-of-order samples, atomic rollback, quality and clock validation,
minimum interval, concurrent retry, exclusive dates, workspace isolation,
retirement, revocation and retained evidence. After this change the complete
backend regression passed 75/75, frontend query/security unit tests 6/6,
production web build, TypeScript and ESLint, and authenticated Chromium
regression 5/5. NuGet used two cached 10.0.16 transitive packages in place of
unavailable 10.0.0 minimum versions; independent GitHub CI remains pending.
