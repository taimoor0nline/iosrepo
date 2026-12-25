# AxonForge — industrial robotics and machinery retrofit roadmap

24 delivery batches. R01–R20 retain their existing identifiers and scope; R21–R24 add dedicated physical robotics, embedded engineering, retrofit engineering and validation work. R01–R15 form the industrial monitoring and retrofit-readiness MMP; R16–R20 are equipment-dependent automation delivery and release gates. AxonForge software development has first priority. No changes to Simvora or CorePlatform are part of this roadmap revision. R01 was delivered and rebaselined after scope expansion; see individual batch records for implementation and verification status. The prior [15-batch robotics roadmap](https://github.com/taimoor0nline/iosrepo/blob/c57b4e562f027e2671123850fa247d3740f81867/docs/ROADMAP.md) and its mapping to the earlier 30 milestones remain available. Robotics functions are retained as bench/research targets or approved equipment-specific interfaces, not removed or duplicated.

## Platform foundation

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R01 | Product boundaries, existing source inventory, upstream provenance, working brand, shared standards and industrial retrofit baseline | Updated scope; targeted reuse review and unresolved OEM/hardware/license gates tracked | Documentation delivered (revised) |
| R02 | .NET domain/application/infrastructure/API projects; PostgreSQL migration baseline; typed site/asset/profile/edge/actor contracts; audited records, filtering, sorting and pagination | Clean build, empty/upgrade DB migration and real PostgreSQL integration tests | Delivered: [implementation and verification](planning/r02-foundation-iteration.md); authenticated endpoints R03 |
| R03 | Local authentication, users, roles/custom permissions, sessions, user/role administration, service identity and audit | Role/permission, credential, session, account recovery and audit tests; deny by default | Standalone API merged into main (3973e9a). [Verification and limits](planning/r03-administration.md) |
| R04 | Next.js/React/TypeScript/Tailwind 4 shared shell, shared grids, calendar date ranges, user filters, icon actions, aligned form/modal/page and read-only detail layouts; standalone email service with SMTP, templates, durable delivery queue, bounded retries, configuration and delivery history | Connected user and role APIs; typecheck, lint, responsive/browser/accessibility and negative authorization tests; SMTP fixture, retry, secret redaction and scoped email administration tests | Merged into main ([PR #8](https://github.com/taimoor0nline/iosrepo/pull/8), CI success); [opt-in self-service recovery](planning/r04-self-service-recovery.md) implemented; real SMTP provider acceptance pending: [R04 iteration](planning/r04-web-email.md) |
| R05 | Organizations, customers/sites, teams, workspaces, role assignments, asset locations, service partner scopes and CorePlatform identity/tenant adapter | Cross-tenant/site denial, standalone mode, identity/provisioning contract tests | Merged into main ([PR #9](https://github.com/taimoor0nline/iosrepo/pull/9), CI success); asset-location assignment implemented: [R05 locations](planning/r05-asset-location-assignment.md); [API-only federated token exchange](planning/r05-federated-session-exchange.md) implemented; provider selection, browser SSO and live certification pending: [R05 iteration](planning/r05-workspaces.md) |

## Industrial edge and retrofit foundation

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R06 | Rust edge agent: device identity and enrollment, lifecycle, signed configuration, local offline operation, time/quality/status envelopes, secure outbound communication and OT trust boundaries | Contract/negative tests, disconnect/reconnect, identity/revocation, isolated-network tests; no actuation path | Partial merged ([PR #10](https://github.com/taimoor0nline/iosrepo/pull/10), all four CI jobs passed including Rust/HTTPS round trip); durable offline observation queue/reconnect merged ([PR #12](https://github.com/taimoor0nline/iosrepo/pull/12)): [R06 offline](planning/r06-durable-offline.md); Modbus acquisition merged in R07; local queue capacity and explicit archival quarantine implemented in [R06 recovery](planning/r06-queue-recovery.md); [bounded multi-batch drain and sizing diagnostics](planning/r06-edge-drain.md) implemented; [Rust native desktop companion and protected local state](architecture/desktop-agent.md) implemented; external gateway interoperability, production sizing and actual device acceptance pending: [R06 foundation](planning/r06-edge-runtime.md) |
| R07 | Read-only industrial connectors: OPC UA, Modbus TCP, MQTT ingest using proven libraries or approved gateways; serial/RS-485 Modbus RTU after selected profile; capability registry, limits on collection, no arbitrary register writes | Independent local protocol fixtures and test servers; selected actual read-only device/firmware in R15. Record per-connector support, no guessed mappings | Partial merged (PR #10): scoped read-only mapping approval registry/API and UI; read-only Modbus TCP and offline acquisition fixture merged ([PR #13](https://github.com/taimoor0nline/iosrepo/pull/13)): [R07 Modbus](planning/r07-modbus-offline.md); native MQTT subscription plus documented OPC UA/RTU MQTT gateway contract implemented: [R07 broker](planning/r07-broker-connectors.md); [additional read-only Modbus register formats and RTU bridge fix](planning/r07-register-formats.md) implemented; selected external gateway/device acceptance and native additional profiles pending: [R07 registry](planning/r07-read-only-channels.md) |
| R08 | Telemetry pipeline: timestamp/unit/quality/provenance, buffering/backpressure, deduplication and durable history, retention, export and recording/replay | Offline and restart recovery, loss/stale/out-of-order tests, throughput and storage budgets, access isolation | Partial merged (PR #10): bounded atomic ingest, idempotent durable history, provenance and shared-grid retrieval; durable spool and bounded recording export/replay-ready offsets merged ([PR #14](https://github.com/taimoor0nline/iosrepo/pull/14); see [R08 recording](planning/r08-recording-export.md)); historical sample playback: [R08 replay](planning/r08-recording-playback.md); manual audited retention and bounded larger export implemented: [retention and export](planning/r08-retention-export.md); opt-in scheduled retention, channel evidence hold and service audit implemented: [R08 scheduling](planning/r08-scheduled-retention.md); [telemetry capacity review and bounded receipt counts](planning/r08-capacity-review.md) implemented; production load benchmark pending: [R08 iteration](planning/r08-telemetry-history.md) |
| R09 | Asset and retrofit project management: machine/model/revision, PLC/ECU/gateway/sensor inventory, channel mapping, document/SOP references, capability/approval gates, commissioning and change history, BOM/quote-ready scope and inspection/installation checklist | Real CRUD, immutable approved configuration revision, sign-off workflow and blocked unapproved capability; no automated physical commissioning | Partial merged (PR #10): real asset create/read/update/archive and audit; existing asset profile extended with machine/model/SOP revision lifecycle ([PR #15](https://github.com/taimoor0nline/iosrepo/pull/15)): [R09 profiles](planning/r09-equipment-profiles.md); revision-linked project, component inventory, BOM and documented commissioning review implemented: [engineering register](planning/r09-engineering-register.md); reviewed BOM specification reuse implemented in [R23](planning/r23-bom-reuse.md); [approved read-only channel reuse](planning/r23-channel-template-reuse.md) implemented; [approved profile reuse with compatibility and lineage](planning/r09-r13-result-exchange.md) implemented; OEM-certified templates and physical sign-off pending: [R09 foundation](planning/r09-asset-management.md) |

## Industrial applications and integrations

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R10 | Simvora integration for approved digital-twin capture/analysis, virtual commissioning, scenario replay, training/virtual controller inputs and existing robot/machinery models | Versioned contract tests, source provenance, independent simulated/measured distinction, no overlapping numerical engines | Partial: optional read-only external catalog/capabilities and local browser rehearsal/trace export ([R10 training](planning/r10-controller-training.md)); versioned approved asset/channel metadata handoff implemented in [R13](planning/r13-handoff.md); offline versioned asset/channel observation capture implemented: [R10 capture](planning/r10-simulation-capture.md); [offline versioned result manifest import](planning/r09-r13-result-exchange.md) implemented; live provider launch, native result contract and acceptance pending: [R10 catalog](planning/r10-simvora-discovery.md) |
| R11 | Condition monitoring, non-safety advisory alarms, fault/event review, maintenance evidence and inspection/camera/perception adapter; send measured data to existing analysis platforms | Replay, data quality, alarm acknowledgment, advisory output, documented limits and false/stale result handling. No automatic maintenance or safety action | Threshold evaluation, advisory event review/acknowledgment and verified-recipient reminder implemented: [R11 advisory monitoring](planning/r11-advisory-monitoring.md); [offline external inspection/perception result import](planning/r09-r13-result-exchange.md) implemented; live camera and external analysis pending |
| R12 | Operator and engineering UI: asset/fleet/site inventory, gateway status, real telemetry/trends, events, reports, retrofit progress, camera viewing where authorized and shared audit/filters | Connected authenticated pages, UI/browser/accessibility tests, export/filter retention, permissions and live/degraded state | Fleet-wide per-asset actual scoped read model with source-specific recency, gateway status, advisories and project counts implemented: [R12 fleet](planning/r12-fleet-overview.md); bounded [telemetry trend and quality reports](planning/r12-telemetry-trends.md) implemented; [exact-byte evidence import/download and operator review](planning/r09-r13-result-exchange.md) implemented; live camera and further reports pending |
| R13 | Integration and extensibility: documented REST/OpenAPI and SDK, EAM/CMMS/ERP references and approved read-only SCADA/export handoff, CorePlatform entitlements and usage; external ROS 2/perception interfaces where justified | Contract, authorization, timeout, idempotency, outage, reconciliation and interoperability tests; no duplicate billing, analytics or SCADA control | Scoped external asset mappings and versioned approved-metadata handoff implemented: [R13 handoff](planning/r13-handoff.md); [read-only Python SDK](../sdk/python/README.md) implemented; [tenant-bound, read-only CorePlatform lifecycle and entitlement status](planning/r13-commercial-status.md) implemented; [opt-in simulation-capture entitlement enforcement](planning/r09-r13-result-exchange.md) implemented; [local capture usage metering](planning/r24-software-closure.md) implemented; external metering/reconciliation, actual package configuration, live vendor and provider acceptance pending |
| R14 | Operational readiness: standalone/on-prem deployment, segmented security architecture, backup/recovery, edge software inventory, authorized signed update/rollback, logging, diagnostics, vulnerability and deployment checks | Reproducible deployment, key rotation/revocation, dependency audit, threat review, recovery/offline tests, security acceptance | Candidate segregated Compose topology, nonce security headers, scoped proxy trust, health and backup/disposable restore scripts implemented: [R14 deployment](planning/r14-operational-readiness.md); offline signed artifact verification implemented; [disposable Compose deployment and actual backup/restore CI checks](planning/r14-r18-readiness-iteration.md) added; platform-specific updates/rollback, production deployment and vulnerability acceptance pending |
| R15 | Software regression, product documentation, release/license review and supervised read-only industrial pilot on one authorized stationary asset (e.g. non-safety-critical motor/pump or conveyor monitoring point) | Software acceptance plus actual paired gateway/device measurements, OEM/owner authorization, installation and security approval; report pilot blocked separately if equipment absent | Final [software acceptance plan](planning/r15-acceptance-plan.md) prepared; [scoped revision-linked pilot evidence report and software workflow checks](planning/r14-r18-readiness-iteration.md) implemented; consolidated release, license/security review and actual read-only pilot pending |

## Equipment-specific automation (not included in a monitoring-only release)

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R16 | Retrofit feasibility and independent safety design: select machine/revision and supported OEM interface, hazard analysis, applicable standards, qualified engineering sign-off; isolated low-energy bench for authorized input/operation validation (SO-101, rover or approved lab rig) | Approved project safety plan, documented limits and independent safe-stop authority; equipment and isolated bench evidence. No field actuation | [Independent documentation review and explicit engineering categories](planning/r14-r18-readiness-iteration.md) implemented; selected equipment, actual feasibility and professional safety acceptance pending |
| R17 | Local equipment-specific command adapter for selected supported stationary machine/bench interface; separate read-only/command capability, explicit operator authority and approval workflow, command/feedback audit, fail-closed fault handling | OEM interface verification, test bench fault/link-loss/stale/duplicate tests, independent protective function validation and professional authorization before powered operation | [Virtual-only authority and fault scenario evaluator](planning/r14-r18-readiness-iteration.md) implemented; OEM-specific physical adapter and actual bench verification pending |
| R18 | Supervised industrial automation/remote operator pilot: approved dedicated controls, local authority, permission/lease management, observation feedback, safe handover; validation on isolated site-approved equipment | Qualified operator/engineer-reviewed commissioning, independent stop and control authority tests; rollback and customer acceptance. No general-purpose Internet machine control | [Audited virtual rehearsal UI and SIL evidence](planning/r14-r18-readiness-iteration.md) implemented; actual local control authority, site pilot and customer acceptance pending |
| R19 | Selected construction/mining mobile/hydraulic equipment retrofit profile and field trial; approved OEM interface/gear, equipment-specific operating constraints, communications and field conditions | Manufacturer/owner permission, independent functional safety and site validation, defined operational envelope, recorded field evidence. No generic drive-by-wire support or autonomous operation claim | Industry-specific documentation workflow implemented ([R19–R23](planning/r19-r23-engineering-iteration.md)); equipment and field acceptance gated |
| R20 | Industry-specific packages and project delivery: manufacturing and O&G approved non-safety functions, additional validated construction/mining equipment profiles, customer rollout/handover, support, service documentation | Per-equipment and per-site commissioning, security, legal/applicable standards, customer and engineering acceptance. No SIS/ESD replacement and no hazardous-area deployment without required approval | Industry-tailored review and scoped handover package implemented ([R19–R23](planning/r19-r23-engineering-iteration.md)); site/customer acceptance gated |

## Dedicated robotics and embedded engineering

These work packages extend rather than replace the existing delivery batches. Schedule by dependencies, not the numeric order alone. Support is limited to selected, documented hardware; the software can be developed and tested in isolation, but powered operation needs independent equipment acceptance.

| Batch | Scope | Dependencies and acceptance evidence | Status |
|---|---|---|---|
| R21 | ODRI-inspired physical robot engineering: robot profiles for arms, mobile robots, quadrupeds and bipeds; versioned joint/link/actuator definitions, URDF import/validation, CAD and BOM references, calibration records and hardware compatibility | R02/R09 model and profile foundations; R06 gateway lifecycle; parse/validation and profile round-trip tests, provenance and bench evidence for each supported robot. Reuse R17/R18 for approved actuation; do not create another kinematics/dynamics or simulation engine. | Engineering artifact reference register implemented ([engineering register](planning/r09-engineering-register.md)); bounded structural URDF import, joint/link tree and digest matching implemented: [R21 URDF](planning/r21-urdf.md); reported joint calibration comparison and immutable draft evidence implemented ([R19–R23](planning/r19-r23-engineering-iteration.md)); CAD and actual bench acceptance gated |
| R22 | Embedded systems: controller/board registry and firmware artifacts; ESP32, STM32, Arduino, Raspberry Pi, Jetson and RP2040/RP2350 profile candidates; integrate supported ESP-IDF, FreeRTOS, Zephyr, micro-ROS and vendor toolchains; versioned builds, authorized flashing, diagnostics and approved update/rollback | R06 identity/security, R14 signed update lifecycle; choose a board/toolchain first, build reproducibility and artifact verification, device-specific flashing/recovery tests; no blanket board or RTOS support claim. C/C++ or Rust as supported by the selected hardware. | Firmware artifact and board category register implemented ([engineering register](planning/r09-engineering-register.md)); browser-local artifact SHA-256 calculator, optional small immutable artifact verification and offline signed manifest verification implemented; non-flashable Rust Cortex-M0+ library cross-build and digest manifest fixture added ([R19–R23](planning/r19-r23-engineering-iteration.md)); device firmware/SDK, flashing and hardware acceptance gated |
| R23 | Industrial retrofit engineering extensions: reusable machine/interface/capability templates, PLC and gateway mapping, sensor/actuator and documentation inventory, retrofit BOM and approval packages for selected construction, mining, manufacturing and oil/gas equipment | Extend R07/R09/R11; mapping/reference validation and traceable approvals, read-only protocol fixtures. R16–R20 own machine-specific control and field acceptance; no duplicate protocol clients, generic write endpoints or safety-controller replacement. | Project-linked component/BOM/checklist/handover records implemented ([engineering register](planning/r09-engineering-register.md)); reviewed BOM reuse implemented: [R23 BOM](planning/r23-bom-reuse.md); [approved read-only channel template reuse](planning/r23-channel-template-reuse.md) implemented; same-industry reviewed checklist category reuse as blocked drafts implemented ([R19–R23](planning/r19-r23-engineering-iteration.md)); manufacturer-specific templates and site acceptance gated |
| R24 | Hardware validation and commissioning evidence management: distinct software-in-the-loop (SIL), hardware-in-the-loop (HIL), physical bench and site test cases, revision-linked results, measured/fixture/external simulation provenance and approval/rollback records | R14/R15 and R21–R23; software acceptance verifies test workflows and evidence integrity; physical validation requires actual identified equipment and qualified review, and never follows automatically from a software pass. Local fixtures enable standalone testing; external simulators are optional. | Reported SIL/HIL/bench/site evidence and documentation review register implemented ([engineering register](planning/r09-engineering-register.md)); explicit reported provenance and simulator-vs-physical evidence constraints implemented: [R24 evidence](planning/r24-provenance.md); browser-local digest helper and [server-verified small immutable evidence](planning/r24-stored-artifacts.md) implemented; [reviewed test case register, exact case/version evidence binding, independent review, rollback reference and 1 MiB bounded artifact custody](planning/r24-software-closure.md) implemented; large external storage and actual execution/physical acceptance gated |

## Execution order

1. R02–R05: persistent application foundation, identity/RBAC, shared UI and workspace scope.
2. R06–R09: edge, approved read-only protocols, observations and retrofit records. Begin R21–R23 software foundations as the corresponding reusable contracts become available.
3. R10–R14: AxonForge-owned optional integration boundaries, advisory monitoring, management UI and security/deployment. R10/R13 implement only the AxonForge side; external system changes and live cross-product certification are deferred to their own review. Standalone operation must not depend on either external product.
4. R15: software acceptance for the monitoring MMP. Report the real read-only pilot separately if equipment is unavailable. Continue completing R21–R24 software against appropriate fixtures and evidence records.
5. R16–R20 and physical R21–R24 acceptance: selected equipment, separate engineering review and commissioning; keep physical control disabled until the corresponding gates are met.

## Release gates

R01–R15 are the earliest product path; read-only MMP excludes physical command output. R15 software acceptance and physical read-only pilot acceptance must be tracked separately. R16–R20 are not automatically accepted because software is merged or because a simulation passes. Use only selected equipment and approved capabilities. No full heavy-machine manufacture, generic write protocol or unbounded autonomous control. The R21 software profile scope includes ODRI-inspired robots; advanced quadruped/hand powered operation, torque/impedance/dynamics and autonomy remain equipment-dependent research until separately approved. Report each R21–R24 software result separately from actual hardware commissioning.

At the end of each iteration, report completed and remaining batches, software versus hardware acceptance, test evidence, blockers and merge status. Email is an application notification service, not a safety channel; credentials must be stored outside source control, recovery messages must use verified recipients, and delivery failures must not bypass authorization. Reuse this service for R11 advisory notifications.

Every batch uses a dedicated branch, real implementation, verified evidence and [shared UI](standards/ui-ux-standards.md)/[API](standards/api-standards.md) standards. Require relevant automated checks and actual device/site evidence where specified. No fake controls or hardware claim. Cite exact revisions in private project records for proprietary dependencies and do not copy or expose private implementation material in this public repository. Do not duplicate existing simulator or SaaS features. See [industrial retrofit scope](planning/industrial-retrofit-scope.md) and [architecture](architecture/system-architecture.md).

## Five-batch delivery iterations

Iteration 1: R04–R08 (this group); next R09–R13, then R14–R18, R19–R23, and R24 as the final single-batch group. Hardware-specific items use documented acceptance gates, not fictitious implementation or certification. Each iteration has five dedicated batch workstreams where five remain and a consolidated integration review before merging. Final comprehensive validation remains separately tracked.

### Simulator-ready software closure

R24 and the desktop companion complete the final planned local software iteration against the documented fixture scope. Track actual hardware and external integrations, production acceptance and device-specific installation as the next phase, not as silently accepted functionality. See [R24 closure](planning/r24-software-closure.md) for exact implementation, limits and CI acceptance requirements.

## Integration and production roadmap

The following phase follows the simulator-ready R01–R24 milestone. Each five-batch group is reviewed and verified before merging. [INT-01–INT-05 implementation and live acceptance gates](planning/int01-int05-integration.md).

| Iteration | Batches | Scope |
|---|---|---|
| 1 | INT-01–INT-05 | Commercial directory onboarding/SSO, measured nonfinancial usage delivery, mounted SMTP secrets, signed desktop distribution and integrated/standalone deployment; live provider and actual production acceptance tracked explicitly |
| 2 | INT-06–INT-10 | Selected USB/HID, Bluetooth, serial/RS-485, Modbus/OPC UA and MQTT hardware integration |
| 3 | INT-11–INT-15 | Live Simvora, simulation mapping, selected embedded boards and ROS 2 |
| 4 | INT-16–INT-20 | PLC/SCADA, camera/perception, selected OEM adapters, qualified bench and HIL |
| 5 | INT-21–INT-25 | Performance, security/license review, customer pilot, commissioning acceptance and commercial release |

The final software iteration covers [scoped reporting](planning/int21-scoped-reporting.md),
[request limits and dependency evidence](planning/int22-release-audit-gate.md),
[pilot and commissioning documentation](planning/int23-int24-pilot-workflow.md)
and [deployment and recovery](planning/int25-release-recovery.md).
Production and equipment acceptance still require independent validation.

[INT-06–INT-10 connectivity delivery and remaining physical acceptance](planning/int06-int10-connectivity.md) describes the software contracts, native inventory and read-only integration limits.

[INT-06–INT-25 software preparation and external acceptance matrix](planning/int06-int25-integration.md) documents the remaining integration gates; fixture results are not physical or commercial approval.

[QA-01–QA-05 acceptance plan and evidence locations](planning/qa01-qa05-acceptance.md). External hardware and production acceptance remain separate gates.

[INT-15 site-local ROS 2 MQTT relay](planning/int15-ros2-mqtt-relay.md) extends the existing scalar observer and approved gateway path; live DDS/broker/device acceptance remains gated.

## OEM and provider development

AxonForge development is complete for the following extensions. Commissioning,
live provider setup and customer acceptance remain open.

| Area | AxonForge implementation | Deployment dependency |
|---|---|---|
| INT-18 | [Generic OEM parameters, signals, review and export](planning/oem-registry.md) | Reviewed site mapping, compatible local connector and equipment |
| INT-01–02 | [Provider setup](planning/provider-setup.md) and [usage reconciliation](planning/coreplatform-usage-reconciliation.md) | Tenant-scoped credentials, real receipts and independent financial reconciliation |
| INT-11–12 | [Opt-in Studio result import](planning/simvora-result-exchange.md) into draft SIL evidence | Studio provider with results enabled, migration, linked accounts and owner release |
| INT-23–24 | Pilot review now detects OEM approval changes | Recheck documentation after an OEM revision changes |

[INT-01 through INT-25 simulator validation, 21 December 2026](planning/int01-int25-simulator-validation.md) records the local checks and remaining acceptance work.

[Provider, OEM, vision and Docker follow-up](planning/provider-and-deployment-validation.md)

### Organization access

The [INT-26 through INT-30 guide](planning/organization-access.md) covers deployment, API contracts and local validation.

| Batch | Capability | Deployment decision |
| --- | --- | --- |
| INT-26 | Organization directory, rename and workspace provisioning | Choose and pin platform operators |
| INT-27 | Verified workspace linking and session switching | Require local accounts in both workspaces |
| INT-28 | Multiple roles and module permissions | Review inherited administrator grants |
| INT-29 | Restricted internal and partner accounts | Approve sites and asset selections |
| INT-30 | Delegated invitations and seat limits | Set local caps or verify a CorePlatform seat entitlement |

### Edge and commercial reliability

See the [INT-31 through INT-33 implementation and validation](planning/int31-int33.md).

| Batch | Capability | Acceptance dependency |
| --- | --- | --- |
| INT-31 | Isolated source failures and local queue safeguards | Site connectivity and sustained edge operations |
| INT-32 | Continuous MQTT collection and protocol-qualified OEM source mappings | Approved equipment, gateway interoperability and measured broker load |
| INT-33 | Bounded multi-workspace scheduled usage delivery | Live CorePlatform quotas, reconciliation and multi-replica capacity |

### Audit integrity, vision releases and coordinated scheduling

See the [INT-34 through INT-36 implementation and validation](planning/int34-int36.md).

| Batch | Capability | Acceptance dependency |
| --- | --- | --- |
| INT-34 | Append-only database history and least-privilege deployment checks | Independent security assessment, privileged database administration and audit custody |
| INT-35 | Site-qualified model/camera release selection and held-out accuracy monitoring | Actual model, camera, approved independent datasets and site change control |
| INT-36 | Shared database cycle lease, persistent round-robin cursor and operator cycle health | Identical current replica configurations, live provider quotas and cluster failure/load validation |

### Shared request limits, vision governance and audit export

See the [INT-37 through INT-39 implementation and validation](planning/int37-int39.md).

| Batch | Capability | Acceptance dependency |
| --- | --- | --- |
| INT-37 | Shared API admission quotas and fail-closed request limits | Production ingress configuration, database resilience and sustained load |
| INT-38 | Scoped vision release lifecycle and controlled selection download | Independently qualified model/evidence and site-controlled deployment |
| INT-39 | Signed scoped audit export and provider recovery review | Trusted key custody, live provider reconciliation and external monitoring |

### Operational alerting, controlled gateway configuration and recovery

See the [INT-40 through INT-42 implementation and validation](planning/int40-int42.md).

| Batch | Capability | Acceptance dependency |
| --- | --- | --- |
| INT-40 | Opt-in workspace operational email alerts, incident deduplication and bounded escalation | Authorized SMTP relay, verified administrators and live service outage exercises |
| INT-41 | Scoped managed read-only gateway configuration releases and exact digest acknowledgements | Enrolled site gateways, approved leases and local deployment confirmation |
| INT-42 | Release-bound backup manifests, verified disposable restore and schema acceptance | Protected independent backup custody, recovery objectives and production deployment rehearsal |

### Configuration recovery and tenant operational review

See [INT-43 through INT-45](planning/int43-int45.md) for the implemented scope and acceptance limitations.

| Batch | Capability | Acceptance dependency |
| --- | --- | --- |
| INT-43 | Compare a previously acknowledged read-only lease and issue an approved restoration with new signature, sequence and immutable source reference | Site approval and device receipt; no arbitrary configuration or credential rollback |
| INT-44 | Workspace-scoped gateway communication health alongside provider, usage and retention status | Live site connectivity and production service monitoring |
| INT-45 | Audited bounded organization catalog export with per-workspace account and active gateway counts | Customer-specific data portability, offboarding policy and retention authorization |

### Provider rotation, edge ingress and deployment assurance

See [INT-46 through INT-48](planning/int46-int48.md).

| Batch | Capability | Acceptance dependency |
| --- | --- | --- |
| INT-46 | Scoped, atomic provider credential-reference rotation | Issued replacement credentials, replica restart, live verification and revocation |
| INT-47 | Managed edge configuration acknowledgement through the device-only proxy, checked against the API contract | Customer ingress, device connectivity and outage/reconnect exercises |
| INT-48 | Exact Compose mount contract and optional trusted HTTPS ingress/certificate readiness checks | Live Docker deployment, trusted TLS, independent security and capacity acceptance |
