# INT-06–INT-10: local connectivity integration

## Scope and current implementation

This iteration extends the existing Rust Desktop Agent and Unix Edge Gateway; it does not introduce a second connectivity framework. All physical monitoring remains read-only, tenant/workspace mapping is approved server-side, and simulation fixtures are explicitly identified. HID discovery cannot authorize control.

| Batch | Implemented software boundary | Outstanding acceptance |
|---|---|---|
| INT-06 | Native HID and serial inventory (OS-reported devices), bounded names, VID/PID and interface-class keys, without paths or serial numbers; explicit one-report HID diagnostic for uniquely matched controller collections | Selected USB device plug/unplug and OS permission tests, actual report layout/input profile |
| INT-07 | HID joystick/gamepad/multi-axis classification and Bluetooth HID/serial transport discovery; local exact-match HID input diagnostics after OS pairing | Physical controller pairing, reconnect and safe input mapping on target OS; do not infer support for every Bluetooth profile |
| INT-08 | Desktop CLI native single-register read-only Modbus RTU FC03/FC04 collection with bounded serial response, CRC, explicit signed-channel revision match and durable queue; Unix PTY fixture | Actual RS-485 adapter/wiring, approved OEM register map, other encodings, multi-master/bus arbitration and supervised physical bench |
| INT-09 | Approved read-only Modbus TCP acquisition; optional site-local OPC UA scalar client with pinned secure session, normalized MQTT bridge | Actual Modbus/OPC UA server/device, approved namespace/node/unit and certificate/credential lifecycle; no bundled Rust OPC UA stack |
| INT-10 | Reuse existing site-local MQTT subscription, exact topic, bounded envelopes, TLS/credential files and signed channel provenance | Real gateway provisioning, sensor protocol mappings, broker credential rotation, disconnect/reconnect and throughput acceptance |

## Safety and trust boundary

- The desktop discover command is inventory only. The separate read-controller diagnostic reads one local report from an explicitly selected supported controller; it neither pairs devices nor routes inputs to equipment. An interface key is a display/classification hint, not a globally unique device identity or a security principal.
- The native Desktop CLI RTU collector uses only register-read function codes 03/04. A site-owned local mapping must match the current server-authorized channel ID, revision, source reference, protocol, provenance and unit before collection. No write function, scan, pairing, or automatic retry is implemented. The Unix Edge Gateway's existing MQTT bridge remains unchanged.
- The pre-existing Edge Gateway collection path must continue checking enrollment, signed channel revision, unit, provenance, interval and queue capacity before each read. Never use the browser or SaaS service for direct machine operations.
- The optional [site-local OPC UA observer](int09-opcua-observer.md) implements the read-only client and certificate-pinned bridge using an isolated upstream library, not a bundled Rust OPC UA stack. No generic PLC/SCADA write endpoint or safety function is enabled.

## Native serial collection (Desktop CLI)

For a selected, independently authorized station, approve a channel with protocol `modbus-rtu`. Stop the GUI before using the CLI's shared state lock; enroll and synchronize first. Supply the locally held mapping by stdin, not SaaS/browser input, with these fields:

- `channelId`, `approvedRevision`: exact approved UUIDs; `sourceRef`, `sourceKind` and `unit`: exact approved channel values.
- `port`: exact OS-enumerated measured serial interface; no automatic selection. A Unix PTY path is permitted only for a fixture channel.
- `baudRate`: 9600, 19200, 38400, 57600 or 115200; `parity`: even/odd with `stopBits` 1, or none with 2; 8 data bits and no software/hardware flow control.
- `unitId` 1–247; `table` input or holding; `register` zero-based address from the approved map; `format` u16 or i16; nonzero finite `scale`.

Run `axonforge-desktop-cli collect-rtu < /private/approved-rtu.json`. The collector sends one 8-byte register-read request, validates one response, and queues one observation for later sync. Receipt time and uncertain quality are intentional: RTU registers provide neither measurement timestamp nor verified quality. A corrupt, unexpected or timed-out response does not queue a sample. The selected adapter must provide its own documented RS-485 direction control and exclusive bus ownership; no software RTS toggling or generic multidrop commissioning is provided. Fixture collection is deliberately limited to Unix PTYs, while the measured path builds for Windows/Linux. Never run against equipment without the selected interface's independent approval.

## Verification

Run the repository CI including `cargo test --locked` for the Rust desktop package and gateway, .NET integration tests, web regression and build checks. The Rust RTU contract tests include known CRC, invalid unit/window/function, mismatched response count, wrong unit, corrupted CRC and exception-frame rejection. Simulator/fixture checks do not establish physical device compatibility.

## Next equipment acceptance gates

Identify an authorized stationary test asset and record controller make/model/firmware, OS and adapter identifiers, cable/bus characteristics, vendor register map, calibration units, approved revision and operator/engineer authority. Run documented disconnect, restart, packet-loss, duplicate/out-of-order, and gateway-revocation tests on an isolated non-hazardous bench. Record actual measured provenance separately from software fixture evidence. All powered command and mobile-machine operations remain deferred to equipment-specific safety review and authorization.
