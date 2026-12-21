# Integration iterations 2–5 — software preparation and external gates

This candidate extends the existing **read-only** software. No generic PLC/ECU, robot, motor or joystick command path is added. No live provider, real equipment, production performance, customer acceptance or commercial release is established by this work.

| Batch | Candidate implementation / reuse | Acceptance still required |
|---|---|---|
| INT-06 | Native desktop OS HID controller collection discovery, local-only | Selected USB/HID model, input mapping and real device |
| INT-07 | OS-reported Bluetooth HID and serial interface discovery | Pairing through approved OS procedure, selected hardware, connection and disconnect behavior |
| INT-08 | OS serial enumeration; existing approved RTU gateway path; native Desktop CLI single-register read-only RTU collection | RS-485 wiring, selected adapter and approved read-only register/interface map; qualified bench |
| INT-09 | Read-only Modbus TCP; site-local pinned OPC UA client and existing MQTT-normalized OPC UA/RTU bridge | Real PLC/server/gateway, security and manufacturer-approved mappings |
| INT-10 | Existing TLS MQTT exact-topic ingestion and durable observations | Broker credentials, ACLs, sensor and receipt quality at site |
| INT-11 | Scoped mounted Simvora settings, per-request capability check and fixture token rotation | Live catalog, token lifecycle and provider entitlements |
| INT-12 | Scoped Studio launch, [released result import](simvora-result-exchange.md) and offline simulation manifests | Live linked users, tokens, entitlements and release verification |
| INT-13 | ESP32-C3-DevKitM-1 reference ADC firmware and serial decoder, local cross-build passed | Supervised flash, recovery and electrical validation |
| INT-14 | Raspberry Pi Pico and Nucleo-F401RE reference ADC firmware and serial decoder, both local cross-builds passed | Physical compatibility, supervised flashing, calibration and recovery |
| INT-15 | Optional ROS 2 Float64 read-only local observer and MQTT relay | Approved DDS/SROS2 setup, actual topic/type/timestamp mapping and site broker ACL |
| INT-16 | Existing read-only PLC/SCADA path and current-revision evidence coverage | OEM-approved addresses, permissions and site verification |
| INT-17 | V4L2 exposure check and model-bound external inspection metadata import | Actual camera, site consent/driver compatibility; external defect/vision provider selection |
| INT-18 | OEM Modbus TCP identity verification, unambiguous channel approval and template profile revision enforcement | Selected OEM model/manual/register map and owner approval; physical validation |
| INT-19 | Structured reported bench manifest import, calculated limit comparison, atomic exact-case evidence binding | Qualified stationary physical bench, approved limits, measured collection and review |
| INT-20 | Structured reported HIL manifest import, current project/profile/case binding, retained original bytes | Qualified HIL rig, approved limits, independent verification and actual evidence |
| INT-21 | [Scoped indexes, multi-tenant workload and database recovery tests](int21-scoped-reporting.md) | Production load, sizing, failover and latency targets |
| INT-22 | [Per-actor API budgets, scan checks and reproducible Cargo notice verification](int22-release-audit-gate.md) | Current advisory disposition, license review and security assessment |
| INT-23 | [Project pilot registration, deployment records and support history](int23-int24-pilot-workflow.md) | Authorized customer, site selection and support and data policies |
| INT-24 | [Site-bound report import, independent review and asset, site and evidence version checks](int23-int24-pilot-workflow.md) | Qualified commissioning, actual measurements and independent site approval |
| INT-25 | [Running deployment checks, image comparison and verified disposable restores](int25-release-recovery.md) | Target environment rehearsal, OS-trusted signing, live providers, commercial reconciliation and release authorization |

## Code review and upgrade notes

The [implementation review](int01-int25-code-review.md) records the source
paths checked, fixes, deployment compatibility and local regression evidence.

## Local desktop

Use Local devices → Refresh or `axonforge-desktop-cli discover`. Discovery does not require enrollment, does not read input reports, open serial ports, pair devices, upload inventory or grant control authority. Only standard HID joystick, gamepad and multi-axis usage collections are classified. A driver may omit usage/bus metadata; enumeration is not proof that a device is available to open. Serial information is OS-reported; RS-485 cannot be inferred from a serial port. The bounded list excludes serial numbers and HID paths; use it only as a hint for equipment selection. Linux binaries require hidraw access as applicable and libudev; managed OS permissions are preferred over elevated execution.

Dependencies: hidapi 2.6.3 (upstream multi-license HIDAPI notices and Rust wrapper), serialport 4.7.3 (MPL-2.0); review exact selected transitive license metadata and preserve required notices before distribution. No third-party source copied into the repository.

## Simulation and embedded

Add the existing Simvora section to the operator-mounted integrated config.json, with private token file references. See R10 configuration. Linked users can use one-time launch and import explicitly released Studio results when both deployments enable the corresponding capabilities.

The three original cross-build targets produce non-flashable Rust diagnostic libraries. The additional PlatformIO reference firmware targets three named development boards and emits bounded raw ADC frames; all three local cross-builds passed. Physical acceptance remains open.

The optional ROS 2 adapter is `python3 tools/integration/ros2_observe.py --topic /approved/scalar --unit m/s`, within an authorized ROS environment. It only subscribes to an exact std_msgs/msg/Float64 topic and writes normalized JSON lines locally. It never writes to ROS topics, equipment or MQTT. Float64 lacks a source timestamp and quality, so receipt time is recorded with uncertain quality. An approved site-owned relay must translate source provenance, enforce scope and publish the existing MQTT schema with exact topic, TLS, ACLs and non-retained delivery. Do not classify a simulated ROS source as measured. The disposable ROS fixture uses an isolated local software publisher, not hardware.

## Case coverage and release evidence

The existing project pilot report groups current-revision test cases by environment: draft, retired, reviewed with no current reviewed result, reviewed with only reported pass, or reviewed with a reported fail/blocked result. Exact case version, scope, profile revision and category must match. A reviewed non-pass takes precedence, and multiple outcomes do not inflate the case count. This is counts of documentation, not a safety verdict or a fresh artifact rehash. Existing independent review and artifact download verification remain the source of individual record evidence.

CI captures package inventories and NuGet/npm audit output including exit codes; findings, network failure and missing Rust advisory review are not passed security checks. Review the specific candidate workflow artifacts before sign-off. Concurrent read verification on a disposable workspace is not a throughput or SLA certification.

The exact candidate workflow result is the software verification record. Continue to use the R15 acceptance plan and R24 test cases for real integration; do not close physical or commercial gates based on fixtures or merged source.

See [INT-12–18 software integration](int12-int18-software.md) for candidate configuration and remaining external gates.

See [bench and HIL result exchange](int19-int20-bench-hil.md) for the structured report contract.
