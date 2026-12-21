# INT-06–INT-10: local connectivity integration

## Scope and current implementation

This iteration extends the existing Rust Desktop Agent and Unix Edge Gateway; it does not introduce a second connectivity framework. All physical monitoring remains read-only, tenant/workspace mapping is approved server-side, and simulation fixtures are explicitly identified. HID discovery cannot authorize control.

| Batch | Implemented software boundary | Outstanding acceptance |
|---|---|---|
| INT-06 | Native HID and serial inventory (OS-reported devices), bounded names, VID/PID and interface-class keys, without paths or serial numbers | Selected USB device plug/unplug and OS permission tests, human interaction, approved input profile and actual device reads |
| INT-07 | HID joystick/gamepad/multi-axis classification and Bluetooth HID/serial transport discovery | Physical controller pairing, reconnect, reading reports and safe input mapping on target OS; do not infer support for every Bluetooth profile |
| INT-08 | Read-only Modbus RTU FC03/FC04 request/response protocol contract with CRC, unit/function/count/window enforcement and negative tests | Configured RS-485 serial-port transport, timeout/reconnect, bus arbitration, an approved local gateway-to-channel mapping and bench measurements |
| INT-09 | Reuse existing approved read-only Modbus TCP acquisition; OPC UA flows through an approved gateway-to-MQTT measurement contract | Native OPC UA client/session/cert trust and selected server interoperability are not delivered; actual Modbus/OPC UA device acceptance |
| INT-10 | Reuse existing site-local MQTT subscription, exact topic, bounded envelopes, TLS/credential files and signed channel provenance | Real gateway provisioning, sensor protocol mappings, broker credential rotation, disconnect/reconnect and throughput acceptance |

## Safety and trust boundary

- The desktop discover command is inventory only and does not pair, open ports, inspect controller reports or route operator inputs to equipment. An interface key is a display/classification hint, not a globally unique device identity or a security principal.
- The RTU helper constructs only register-read function codes 03/04. It does not establish a serial connection or receive live telemetry. Site-owned connector configuration, server-signed approved channel mapping and fail-closed collection remain required before connecting to industrial equipment.
- The pre-existing Edge Gateway collection path must continue checking enrollment, signed channel revision, unit, provenance, interval and queue capacity before each read. Never use the browser or SaaS service for direct machine operations.
- OPC UA is currently a documented approved gateway-to-MQTT bridge, **not** a native OPC UA stack. No generic PLC/SCADA write endpoint or safety function is enabled.

## Verification

Run the repository CI including `cargo test --locked` for the Rust desktop package and gateway, .NET integration tests, web regression and build checks. The Rust RTU contract tests include known CRC, invalid unit/window/function, mismatched response count, wrong unit, corrupted CRC and exception-frame rejection. Simulator/fixture checks do not establish physical device compatibility.

## Next equipment acceptance gates

Identify an authorized stationary test asset and record controller make/model/firmware, OS and adapter identifiers, cable/bus characteristics, vendor register map, calibration units, approved revision and operator/engineer authority. Run documented disconnect, restart, packet-loss, duplicate/out-of-order, and gateway-revocation tests on an isolated non-hazardous bench. Record actual measured provenance separately from software fixture evidence. All powered command and mobile-machine operations remain deferred to equipment-specific safety review and authorization.
