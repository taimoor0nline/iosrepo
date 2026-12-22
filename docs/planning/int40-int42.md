# INT-40–42 — Operational controls, managed gateway configuration and recovery

22 December 2026. These changes extend existing components: provider recovery,
the encrypted email outbox, the edge signer and credential model, and the
existing backup/restore and deployment acceptance tooling. No simulation
engine, billing engine or device command path is added.

| Batch | Software scope |
| --- | --- |
| INT-40 | Explicit deployment enablement and workspace opt-in; verified human administrator recipient, bounded provider checks, deduplicated initial and escalation records, durable queued notifications and current evidence-driven incident closure. |
| INT-41 | Scoped configuration release issuance, approved read-only lease duration, immutable exact signed payload and generation/sequence binding, authenticated digest acknowledgement with stale rejection, and operator release history. |
| INT-42 | Snapshot-bound backup verification and disposable restore acceptance: archive digest, migration state and data inventory comparison, and deployment schema checks. |

Apply the new migrations as the migration owner. Reapply runtime grants
before replacing the API replicas, verify the restricted role, then enable
operator-approved deployment settings. Existing standalone workflows remain
available. See [provider setup](provider-setup.md), [release and recovery
checks](int25-release-recovery.md) and [database deployment](../deployment/postgresql.md).

Operational alert messages are advisory, not safety alarms. SMTP relay
acceptance does not guarantee inbox delivery. Gateway acknowledgement
establishes the device's assertion of exact signed configuration receipt
and durable cache, not physical installation or operating approval.
Existing unmanaged gateways retain legacy behavior until managed issuance.
No remote executable installation or physical actuation is enabled.

Only trusted, encrypted backup storage and independently retained verification
evidence should be used for production. A disposable restored database must
not be promoted automatically. External secrets, signing keys, container
images, OEM mappings and deployed model assets require separately managed
recovery and acceptance.

## Focused verification and deployment limitations

- [Operational alert implementation](operational-alerts.md): focused .NET
  PostgreSQL alert, audit and email suite passed (12 tests, overlaps the full
  regression). The worker claims one due workspace per iteration, 15 seconds
  apart per replica; validate sustained fleet and provider capacity. The
  separate enabled Chromium fixture exercised verified recipient enrollment,
  a scheduled four-lane check and disable.
- [Gateway configuration releases](edge-configuration-releases.md): five
  focused .NET gateway tests passed (overlap full regression). The compiled
  Rust HTTPS managed-release fixture passed exact cached payload
  acknowledgement, lost receipt retry and signed replay rejection. The
  broader edge round-trip reached MQTT but could not finish without
  `mosquitto_passwd`. Managed release validity is per gateway, not arbitrary
  remote configuration or fleet campaigns.
- Recovery checks: 15 focused Python tests passed (part of deployment
  regression). Against PostgreSQL 17.12, 48 exact migrations and 50 public
  tables (including one synthetic scope table) were inventoried, 41 scoped.
  An exported snapshot remained consistent during a concurrent same-count
  scope change; the subsequent live drift was detected, and the inventory
  matched a disposable PostgreSQL template clone. This was not a dump/restore
  drill: Docker and the PostgreSQL client utilities `pg_dump`, `pg_restore`,
  `psql` and `createdb` were unavailable. The updated scripts provide the
  full archive rehearsal on the approved operator host.
- Python regression: 123 passed; four Docker-dependent tests skipped.
- Rust engine/edge and embedded fixture: 26 passed. Desktop GUI build not
  repeated due to the existing unavailable system GUI dependency.
- Web: 47 unit tests, TypeScript, ESLint and production build passed.
  Separate cross-site PKCE SSO browser fixture passed.
- PostgreSQL migration-owner and restricted runtime role permission/mutation
  checks passed; all 12 intentionally excessive-grant scenarios rejected.

No production SMTP relay, live customer providers, physical equipment,
container deployment, independent security/license assessment or production
capacity/recovery objective validation was performed.

## Combined software regression

- .NET: 227/227 passed, including actual migrated PostgreSQL test databases.
- Playwright: 28/28 connected browser scenarios passed on the production
  frontend and dedicated restricted registry login, with separate migration
  owner. The alert scenario ran in both default-disabled and enabled
  deployments. Gateway issuance, wrong digest rejection, acknowledgement,
  role denial and responsive layout were exercised. Existing CorePlatform
  and Simvora contract fixtures also passed. Full-page screenshots record
  the actual local URLs.
