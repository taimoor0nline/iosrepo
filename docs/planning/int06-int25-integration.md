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
| INT-12 | Reuse exact revision/unit/provenance capture and offline external result exchange | Actual provider-owned simulation mapping/results/launch contract |
| INT-13 | ESP32-C3-class RISC-V CPU library cross-build | Exact Espressif board, real firmware/toolchain and flash/recovery |
| INT-14 | RP2040 and STM32-class CPU library cross-build | Selected Arduino/STM32/RP2040 board and hardware-specific drivers/firmware |
| INT-15 | Optional ROS 2 Float64 read-only local observer and MQTT relay | Approved DDS/SROS2 setup, actual topic/type/timestamp mapping and site broker ACL |
| INT-16 | Existing read-only PLC/SCADA path and current-revision evidence coverage | OEM-approved addresses, permissions and site verification |
| INT-17 | Existing external perception result import and scoped evidence | Actual camera, image consent/retention and provider adapter |
| INT-18 | Existing equipment profiles and approved mappings + case coverage | OEM model/protocol selection, documentation and owner approval |
| INT-19 | Existing bench case/evidence registry and coverage | Qualified stationary physical bench and review |
| INT-20 | Existing HIL case and measured evidence registry and coverage | Qualified HIL rig, independent verification and actual evidence |
| INT-21 | Bounded concurrent cross-workspace report fixture | Production-like load, latency budgets/storage sizing and resiliency |
| INT-22 | NuGet/npm/Rust CI inventories and advisory evidence; fail-closed candidate release gate | Remediate findings and warnings, transitive license review, security assessment |
| INT-23 | Existing scoped pilot register, exact-version case coverage | Authorized customer, selected site, support and data policies |
| INT-24 | Existing independent case/result review, retained artifacts, coverage | Qualified commissioning, actual measured evidence and independent sign-off |
| INT-25 | Existing deployment, backup/restore and signed desktop package tooling | OS-trusted signing, live providers, commercial reconciliation, release authorization |

## Local desktop

Use Local devices → Refresh or `axonforge-desktop-cli discover`. Discovery does not require enrollment, does not read input reports, open serial ports, pair devices, upload inventory or grant control authority. Only standard HID joystick, gamepad and multi-axis usage collections are classified. A driver may omit usage/bus metadata; enumeration is not proof that a device is available to open. Serial information is OS-reported; RS-485 cannot be inferred from a serial port. The bounded list excludes serial numbers and HID paths; use it only as a hint for equipment selection. Linux binaries require hidraw access as applicable and libudev; managed OS permissions are preferred over elevated execution.

Dependencies: hidapi 2.6.3 (upstream multi-license HIDAPI notices and Rust wrapper), serialport 4.7.3 (MPL-2.0); review exact selected transitive license metadata and preserve required notices before distribution. No third-party source copied into the repository.

## Simulation and embedded

Add the existing Simvora section to the operator-mounted integrated config.json, with private token file references. See R10 configuration. No launch or live provider result API is assumed.

The three cross-build targets produce independently hashed, reproducible non-flashable Rust libraries, not firmware. CI stores a separate manifest and exact SHA-256 per target; physical acceptance remains not established. Arduino is not a CPU architecture and no generic Arduino firmware is produced.

The optional ROS 2 adapter is `python3 tools/integration/ros2_observe.py --topic /approved/scalar --unit m/s`, within an authorized ROS environment. It only subscribes to an exact std_msgs/msg/Float64 topic and writes normalized JSON lines locally. It never writes to ROS topics, equipment or MQTT. Float64 lacks a source timestamp and quality, so receipt time is recorded with uncertain quality. An approved site-owned relay must translate source provenance, enforce scope and publish the existing MQTT schema with exact topic, TLS, ACLs and non-retained delivery. Do not classify a simulated ROS source as measured. The disposable ROS fixture uses an isolated local software publisher, not hardware.

## Case coverage and release evidence

The existing project pilot report groups current-revision test cases by environment: draft, retired, reviewed with no current reviewed result, reviewed with only reported pass, or reviewed with a reported fail/blocked result. Exact case version, scope, profile revision and category must match. A reviewed non-pass takes precedence, and multiple outcomes do not inflate the case count. This is counts of documentation, not a safety verdict or a fresh artifact rehash. Existing independent review and artifact download verification remain the source of individual record evidence.

CI captures package inventories and NuGet/npm audit output including exit codes; findings, network failure and missing Rust advisory review are not passed security checks. Review the specific candidate workflow artifacts before sign-off. Concurrent read verification on a disposable workspace is not a throughput or SLA certification.

The exact candidate workflow result is the software verification record. Continue to use the R15 acceptance plan and R24 test cases for real integration; do not close physical or commercial gates based on fixtures or merged source.
