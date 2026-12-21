# AxonForge integration code review

Review date 2026-12-21. Baseline `eaa46fd`. This review covers the AxonForge
application, local connectors and deployment tools. The product remains a
read-only equipment monitor. Commissioning records cannot enable machine control.

## Changes to plan for during rollout

- Upgrade the local observers and MQTT relay together. Local inputs must carry
  matching provenance. A measured OPC UA feed needs a current source timestamp.
  Legacy ambiguous mappings are excluded until conflicting approvals are retired.
- Previous pilot snapshots omitted asset and site revisions. Return or reopen
  those records and resubmit after review. The event history remains available.
- Use [separate database connections](int25-release-recovery.md) and set
  `AXONFORGE_RUNTIME_CONNECTION_HOST_FILE` to select the restricted API login.
  Omitting it preserves the previous connection for compatibility. Migrations
  no longer receive provider credentials. Apply grants after migrations.
- Budget fleet, retention and evidence reads together. Request budgets are
  per API replica. Monitor HTTP 429 and respect the retry delay.
- Coordinate [desktop signing](int01-int05-integration.md) with a trusted
  external signer. The verifier requires checksums of the packaged binaries.
  Rebuild older packages that lack valid checksums before rollout.

## Source review by batch

Paths below identify the code examined. Existing paths are listed even when
the review led to no source change in that component.

| Batch | Implementation inspected | Result |
|---|---|---|
| INT-01 | CorePlatformIdentity, IntrospectedFederatedIdentity, CorePlatformProductClient | Reject conflicting identity and directory fields and unexpected introspection responses. |
| INT-02 | CorePlatformCommercialStatus, PostgresCommercialUsageDelivery | Reject ambiguous grants or receipts. Rotate failed attempts so new events can progress. Flag expired or conflicting usage in staging checks. |
| INT-03 | EmailDispatcher, SmtpTransport | Retire invalid envelopes without blocking the next message. |
| INT-04 | tools/desktop/release.py | Check executable bytes against package checksums, support detached signing and reject inconsistent installed state. |
| INT-05 | Compose base and integrated overlay, runtime-grants.sql | Separate provider access from migration and support a restricted API role. |
| INT-06 | desktop-agent devices.rs and controller.rs | Reviewed controller collection filtering, explicit selection and bounded HID reads. |
| INT-07 | desktop-agent devices.rs and controller.rs | Reviewed transport matching and serial inventory. Bluetooth pairing stays local to the OS. |
| INT-08 | serial_collect.rs, rtu.rs, PostgresChannelRegistry | Reviewed read-only RTU frames and CRC. Reject overlapping approved signal bindings. |
| INT-09 | connectors.rs, opcua_observe.py | Reviewed read-only Modbus. Require source timestamps for measured OPC UA and guard against stale or repeated observations. |
| INT-10 | broker.rs, mqtt_relay.py | Check local source provenance before publishing on the configured topic. |
| INT-11 | SimvoraCatalog and SimvoraEndpoints | Check workspace identity, complete pages, unique IDs and exact numeric types. |
| INT-12 | Simvora launch and ExternalResultRules | Preserve provider denial and throttling. Studio advertises no live results API. Imported simulation results remain SIL. |
| INT-13 | firmware/observer and embedded_observe.py | Discard stale serial input at startup and label source provenance. |
| INT-14 | Pico and Nucleo reference observers and shared decoder | Reviewed framing, input bounds and provenance. Firmware source was unchanged. |
| INT-15 | ros2_observe.py and mqtt_relay.py | Bound observer wait time and require matching declared source. |
| INT-16 | observation.py and PostgresObservationStore | Reject precision loss and stale profile dependencies during acquisition. |
| INT-17 | camera_inspect.py and vision_report.py | Enforce consent through capture and check external report metadata against the selected camera, model, provider and project policy. |
| INT-18 | PostgresChannelRegistry, DeviceAccess, PostgresObservationStore | Enforce model compatibility, profile currency and unambiguous mapping at approval and use. |
| INT-19 | ExternalResultRules and PostgresEngineeringRecords | Reject decimal rounding that could change a bench verdict. |
| INT-20 | Physical result parser and case binding | Exercise exact HIL limits, reviewed case versions, atomic retention and independent review. |
| INT-21 | RoboticsWebApp and ActorRequestLimiter | Check required migrations at readiness and budget high-cost reports consistently. |
| INT-22 | Web gateway, release_audit.py and license_inventory.py | Bound and validate upstream responses. Reject malformed scan inventories and ambiguous notices. |
| INT-23 | PilotRules and PostgresPilotWorkflow | Prevent registration or deployment of an archived asset. Preserve support and historical activity. |
| INT-24 | Pilot transitions, stored evidence and validation import | Check site identity on site reports. Invalidate approvals on asset or site revision changes. |
| INT-25 | check_release.py, backup and restore scripts | Check runtime isolation and health. Exercise PostgreSQL recovery and damaged evidence rejection. |

## Local evidence and remaining acceptance

The .NET suite passed 143 tests against PostgreSQL 16.2. Web type checking,
lint, production compilation, 35 web unit tests and 14 Chromium scenarios
passed. The Python suites passed 73 tests. SMTP STARTTLS, encrypted OPC UA,
MQTT QoS 1, external signing with a disposable key and database recovery were
exercised locally. A restricted API login handled 480 requests across two
organizations and 160 synthetic assets with zero unexpected responses. Local
p95 was 78.92 ms and maximum latency was 300.53 ms.

These measurements cover a local API and database. Docker Compose, production
load and failover, live provider access, customer equipment and model selection,
actual measurements, security assessment, license disposition and operating
system trust remain subject to [independent acceptance](qa01-qa05-acceptance.md).
The unchanged Rust and firmware sources were reviewed without rebuilding them
during this pass. The three previous firmware cross-builds are recorded in the
[board notes](int12-int18-software.md).
