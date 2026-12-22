# INT-31–33 — Edge and commercial reliability

22 December 2026. Builds on the Kerberos-enabled main baseline and the
existing read-only edge, OEM registry and commercial integration.

## Implementation

| Batch | Software changes | Local evidence |
| --- | --- | --- |
| INT-31 | Identify failures by protocol and source reference; continue other approved sources after a source-specific failure. Fail closed on shared authorization or persistence failure. | Independent loopback Modbus fixture proves a bad unit and unreachable source do not block a later valid persisted measurement. |
| INT-32 | Keep authorized MQTT subscriptions across collection windows, reconnect with fresh credential reads, bound transient buffering and close stale subscriptions. Align the offline OEM checker and native mapping identity with the server's protocol-qualified references. | MQTT wire fixture covers consecutive windows, replay, wrong-topic, retained and malformed envelopes, reconnect, revision changes, authorization removal and queue capacity; mixed-protocol OEM fixtures validate exact pairing. |
| INT-33 | Bound scheduled CorePlatform work by configurable distinct workspace batches, concurrency and rotating cursor; preserve existing receipt ledger and claims. | Worker scheduling/validation tests and a PostgreSQL-backed two-workspace fixture verify isolated provider failures, tenant credentials, expiry, acceptance and audit evidence. |

The [broker guide](r07-broker-connectors.md), [OEM checker guide](oem-local-check.md)
and [commercial usage guide](coreplatform-usage-reconciliation.md) describe
the operator-facing settings. The latter defaults to one workspace per
cycle and one concurrent worker.

## Validation scope

- Full .NET suite: 205 passed against disposable PostgreSQL 17.12.
- Focused final INT-33 suite: 11 passed, including the additional
  two-workspace test added after the full-suite build.
- Native engine/edge Rust suite: 22 passed. Embedded Rust fixture: 3 passed.
- Python: 48 integration, 28 QA, 3 desktop, 3 embedded and 28 deployment
  tests passed; 4 deployment tests requiring Docker were skipped.
- Web: 44 unit tests, TypeScript, ESLint and production build passed.
- Playwright: 23 connected browser scenarios passed across six cohorts,
  including OEM import, CorePlatform reconciliation, Simvora, organization
  and workspace access. The cross-site SSO fixture also passed. The
  OEM and CorePlatform specifications capture full-page screenshots with
  their actual page URLs.

## Remaining acceptance work

No physical equipment, site network, live tenant or production provider was
used. This is a software increment, not a production acceptance. Broker
workers temporarily pause during management calls. They use MQTT clean sessions
and four transient envelopes per mapping; disconnect or overload can lose
samples before durable storage. MQTT TLS operation at the target broker and
sustained multi-source load need validation. Scheduled usage limits apply per
API process, not globally across replicas. The customer must verify provider
capacity and final financial reconciliation.

Docker was unavailable in this environment; Compose/real container tests
were not repeated. The unchanged Rust desktop-agent suite could not build
because the libudev development package was absent. Physical controller and
vision validation, independent security and license checks, and trusted
signing remain outstanding.
