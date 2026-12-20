# R15 end-of-development acceptance plan (not executed)

The roadmap distinguishes software implementation, final software acceptance, and equipment acceptance. Do not close an item solely because a branch is merged or old CI passed. Keep the exact candidate commit, runtime versions, environment, fixture identity, actual command output and result artifact for each check. Record defects and rerun repaired scope before release. No physical operation is part of the read-only monitoring release.

## Software acceptance matrix

| Area | Required validation on the consolidated candidate |
| --- | --- |
| R02–R05 | Fresh PostgreSQL and upgrade migration; workspace and partner isolation, RBAC, optimistic concurrency, identity recovery, session/credential revocation, audit records, verified-recipient SMTP queue and failure/retry; standalone and optional provider outage behavior. |
| R06–R07 | Rust unit/contract tests, independent HTTPS fixture and read-only Modbus/MQTT protocol fixtures; queue capacity, reconnect, restart, full queue, revocation, explicit archive/quarantine, wrong mapping/revision, credential/CA permissions and TLS. Exercise approved OPC UA/RTU gateway implementations only when available; no native compatibility claim. |
| R08 | Bounded ingest, duplicate and conflicting sequence, replay window, incorrect source time/unit/quality, out-of-order readings, backpressure; large export overflow and provenance; retention preview, stale version/cutoff, explicit authorization and confirmation, transaction rollback, tombstone rejection after purge, advisory evidence preservation; load/storage budgets. |
| R09/R23 | Project/profile scope and immutable approval revision; component/BOM/inspection/handover CRUD, edit/version races, retirement; source/target profile compatibility, 1–100 reviewed BOM copy, lineage, duplicate code rollback and no copied approvals/results. |
| R10/R13 | Disabled/unmapped and available provider fixtures, scope and version, timeout/auth/redirect failure; controller rehearsal/recording playback, offline capture exact channel/revision/unit/provenance, empty/overflow rejection, external mapping uniqueness, handoff package authorization and interoperability. Actual launch/results and CorePlatform commercial/human federation contracts remain separate. |
| R11 | Fresh good threshold transitions, clear/retrigger, no duplicate event, bad/stale/future/out-of-order exclusion, fixture distinction, event snapshot/acknowledgment, verified recipient reminder, throttling/outbox retry; missing camera/perception and automatic notification policy explicitly tracked. |
| R12 | Fleet derived counts, recent vs stale vs fixture-only/no-data, gateway recency, cross-workspace access; full UI regression across all connected modules. |
| R14/R22 | Compose build and startup using disposable secrets/DB, fresh migration, non-root containers, private network boundaries, TLS proxy and exact trusted IP, security headers/no-store/nonce hydration, login rate limits, health/readiness, backup and disposable restore; pinned dependency/license/vulnerability review, offline signed artifact signature/target/sequence/expiry/digest failure. Actual installation/rollback remains selected-platform work. |
| R21/R24 | URDF structure upload/parse, malformed/DTD/numeric/topology rejection, exact byte digest, stale version, review lock and edit invalidation; local hash helper; distinct SIL/HIL/bench/site, reported source validation and immutable review. Reconcile declared measured evidence against actual custody before physical acceptance. |

## Commands for a disposable validation environment

- `cargo test --manifest-path native/Cargo.toml`, then `cargo build --manifest-path native/Cargo.toml --bin edge-agent`.
- `dotnet build src/Robotics.Api` and `dotnet test tests/Robotics.Tests` with the isolated PostgreSQL setting documented in CI.
- From web: `npm ci`, `npm run lint`, `npm run typecheck`, `npm test`, `npm run build`, then the existing disposable `npm run test:browser` harness. Run the existing edge and SMTP Python round-trip fixtures with their documented environment; add focused end-to-end cases for newly implemented workflows.
- On a Docker-capable host: build the candidate Compose topology, verify migration and isolated startup, exercise backup and disposable restore, compare security headers on authenticated and unauthenticated responses, verify browser runtime/console and actual responsive layout.

## Shared UI acceptance

Confirm all production grids use DataTable, server search/sort/paging/status and relevant date/actor filters, correct counts and empty/error/retry states. Use 360, 768, 1024 and 1440 px with long labels; inspect alignment, overflow, icon tooltips and keyboard navigation, modal focus, destructive confirmation, full-page forms versus compact simple dialogs, preserved table state, and unauthorized-action denial. Record screenshots and actual browser console/network failures. Never mark visual acceptance from typecheck alone.

## External and physical release gates

- Live SMTP provider and CorePlatform human federation/entitlements/usage; authorized Simvora launch/result contract; selected EAM/SCADA/perception/camera adapters.
- R15 authorized stationary read-only pilot: identified machine/revision, approved source mapping and measured evidence, site security/owner authorization and professional review. SIL fixture passes are not a substitute.
- R16–R20 require manufacturer/owner-approved equipment selection, hazard/risk assessment, independent protective functions, verified local equipment-specific controls and qualified commissioning. No generic remote PLC/ECU command interface or powered-control endpoint is enabled by this release.
- R21–R24 retain hardware calibration, selected toolchains/builds/flash/recovery, machine-specific templates and actual HIL/bench/site evidence as distinct gates. No unsupported board/robot/machine certification.

Record the final release report only after the checks have actually been executed. This plan itself is not validation evidence.
