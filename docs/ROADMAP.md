# AxonForge — industrial robotics and machinery retrofit roadmap

20 delivery batches: R01–R15 form the industrial monitoring and retrofit-readiness MMP; R16–R20 are equipment-dependent automation delivery and release gates. R01 was delivered and rebaselined after scope expansion; no other batch is implemented by this document. The prior [15-batch robotics roadmap](https://github.com/taimoor0nline/iosrepo/blob/c57b4e562f027e2671123850fa247d3740f81867/docs/ROADMAP.md) and its mapping to the earlier 30 milestones remain available. Robotics functions are retained as bench/research targets or approved equipment-specific interfaces, not removed or duplicated.

## Platform foundation

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R01 | Product boundaries, existing source inventory, upstream provenance, working brand, shared standards and industrial retrofit baseline | Updated scope; targeted reuse review and unresolved OEM/hardware/license gates tracked | Documentation delivered (revised) |
| R02 | .NET domain/application/infrastructure/API projects; PostgreSQL migration baseline; typed site/asset/profile/edge/actor contracts; audited records, filtering, sorting and pagination | Clean build, empty/upgrade DB migration and real PostgreSQL integration tests | Partial: [iteration 1](planning/r02-foundation-iteration.md); persistence and integration acceptance pending |
| R03 | Local authentication, users, roles/custom permissions, sessions, user/role administration, service identity and audit | Role/permission, credential, session, account recovery and audit tests; deny by default | Planned |
| R04 | Next.js/React/TypeScript/Tailwind 4 shared shell, shared grids, calendar date ranges, user filters, icon actions, aligned form/modal/page and read-only detail layouts | Connected user and role APIs; typecheck, lint, responsive/browser/accessibility and negative authorization tests | Planned |
| R05 | Organizations, customers/sites, teams, workspaces, role assignments, asset locations, service partner scopes and CorePlatform identity/tenant adapter | Cross-tenant/site denial, standalone mode, identity/provisioning contract tests | Planned |

## Industrial edge and retrofit foundation

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R06 | Rust edge agent: device identity and enrollment, lifecycle, signed configuration, local offline operation, time/quality/status envelopes, secure outbound communication and OT trust boundaries | Contract/negative tests, disconnect/reconnect, identity/revocation, isolated-network tests; no actuation path | Planned |
| R07 | Read-only industrial connectors: OPC UA, Modbus TCP, MQTT ingest using proven libraries or approved gateways; serial/RS-485 Modbus RTU after selected profile; capability registry, limits on collection, no arbitrary register writes | Independent local protocol fixtures and test servers; selected actual read-only device/firmware in R15. Record per-connector support, no guessed mappings | Planned |
| R08 | Telemetry pipeline: timestamp/unit/quality/provenance, buffering/backpressure, deduplication and durable history, retention, export and recording/replay | Offline and restart recovery, loss/stale/out-of-order tests, throughput and storage budgets, access isolation | Planned |
| R09 | Asset and retrofit project management: machine/model/revision, PLC/ECU/gateway/sensor inventory, channel mapping, document/SOP references, capability/approval gates, commissioning and change history, BOM/quote-ready scope and inspection/installation checklist | Real CRUD, immutable approved configuration revision, sign-off workflow and blocked unapproved capability; no automated physical commissioning | Planned |

## Industrial applications and integrations

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R10 | Simvora integration for approved digital-twin capture/analysis, virtual commissioning, scenario replay, training/virtual controller inputs and existing robot/machinery models | Versioned contract tests, source provenance, independent simulated/measured distinction, no overlapping numerical engines | Planned |
| R11 | Condition monitoring, non-safety advisory alarms, fault/event review, maintenance evidence and inspection/camera/perception adapter; send measured data to existing analysis platforms | Replay, data quality, alarm acknowledgment, advisory output, documented limits and false/stale result handling. No automatic maintenance or safety action | Planned |
| R12 | Operator and engineering UI: asset/fleet/site inventory, gateway status, real telemetry/trends, events, reports, retrofit progress, camera viewing where authorized and shared audit/filters | Connected authenticated pages, UI/browser/accessibility tests, export/filter retention, permissions and live/degraded state | Planned |
| R13 | Integration and extensibility: documented REST/OpenAPI and SDK, EAM/CMMS/ERP references and approved read-only SCADA/export handoff, CorePlatform entitlements and usage; external ROS 2/perception interfaces where justified | Contract, authorization, timeout, idempotency, outage, reconciliation and interoperability tests; no duplicate billing, analytics or SCADA control | Planned |
| R14 | Operational readiness: standalone/on-prem deployment, segmented security architecture, backup/recovery, edge software inventory, authorized signed update/rollback, logging, diagnostics, vulnerability and deployment checks | Reproducible deployment, key rotation/revocation, dependency audit, threat review, recovery/offline tests, security acceptance | Planned |
| R15 | Software regression, product documentation, release/license review and supervised read-only industrial pilot on one authorized stationary asset (e.g. non-safety-critical motor/pump or conveyor monitoring point) | Software acceptance plus actual paired gateway/device measurements, OEM/owner authorization, installation and security approval; report pilot blocked separately if equipment absent | Planned; device acceptance gated |

## Equipment-specific automation (not included in a monitoring-only release)

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R16 | Retrofit feasibility and independent safety design: select machine/revision and supported OEM interface, hazard analysis, applicable standards, qualified engineering sign-off; isolated low-energy bench for authorized input/operation validation (SO-101, rover or approved lab rig) | Approved project safety plan, documented limits and independent safe-stop authority; equipment and isolated bench evidence. No field actuation | Equipment-dependent |
| R17 | Local equipment-specific command adapter for selected supported stationary machine/bench interface; separate read-only/command capability, explicit operator authority and approval workflow, command/feedback audit, fail-closed fault handling | OEM interface verification, test bench fault/link-loss/stale/duplicate tests, independent protective function validation and professional authorization before powered operation | Equipment-dependent |
| R18 | Supervised industrial automation/remote operator pilot: approved dedicated controls, local authority, permission/lease management, observation feedback, safe handover; validation on isolated site-approved equipment | Qualified operator/engineer-reviewed commissioning, independent stop and control authority tests; rollback and customer acceptance. No general-purpose Internet machine control | Equipment-dependent |
| R19 | Selected construction/mining mobile/hydraulic equipment retrofit profile and field trial; approved OEM interface/gear, equipment-specific operating constraints, communications and field conditions | Manufacturer/owner permission, independent functional safety and site validation, defined operational envelope, recorded field evidence. No generic drive-by-wire support or autonomous operation claim | Equipment-dependent |
| R20 | Industry-specific packages and project delivery: manufacturing and O&G approved non-safety functions, additional validated construction/mining equipment profiles, customer rollout/handover, support, service documentation | Per-equipment and per-site commissioning, security, legal/applicable standards, customer and engineering acceptance. No SIS/ESD replacement and no hazardous-area deployment without required approval | Equipment-dependent |

## Release gates

R01–R15 are the earliest product path; read-only MMP excludes physical command output. R15 software acceptance and physical read-only pilot acceptance must be tracked separately. R16–R20 are not automatically accepted because software is merged or because a simulation passes. Use only selected equipment and approved capabilities. No full heavy-machine manufacture, generic write protocol or unbounded autonomous control. Advanced ODRI quadrupeds, robotic hands, torque/impedance/dynamics and autonomy remain future research until separately approved.

Every batch uses a dedicated branch, real implementation, verified evidence and [shared UI](standards/ui-ux-standards.md)/[API](standards/api-standards.md) standards. Require relevant automated checks and actual device/site evidence where specified. No fake controls or hardware claim. Cite exact revisions in private project records for proprietary dependencies and do not copy or expose private implementation material in this public repository. Do not duplicate existing simulator or SaaS features. See [industrial retrofit scope](planning/industrial-retrofit-scope.md) and [architecture](architecture/system-architecture.md).
