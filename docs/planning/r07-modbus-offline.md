# R07 — read-only Modbus TCP adapter

This iteration adds the first actual protocol client, not merely a channel
registry. It uses tokio-modbus 0.17.0 (MIT OR Apache-2.0, slowtec GmbH,
https://github.com/slowtec/tokio-modbus), with its TCP client feature only.
Dependency notices and complete release SBOM review remain part of R15.
Only a single input-register read is called by the adapter. No general-purpose
request, write function, raw packet or remote equipment address is exposed.

The site operator supplies a private, non-symlink JSON connector mapping file
via AXONFORGE_EDGE_CONNECTORS. A mapping has sourceRef, protocol "modbus-tcp",
sourceKind (fixture/measured), endpoint (local socket address), unitId, register,
scale and unit. The approved channel must match protocol, alias, provenance and
unit. Fixture endpoints must be loopback. This software supports an unsigned
16-bit input register with explicit finite scaling; other data types and device
profiles require documented approval and distinct tests. Site network
segmentation, device interface authorization and physical checks remain required.

The local collect command uses the cached approved lease and R06 durable queue;
the run command also acquires due configured observations after each configured
synchronization cycle, including when cloud communication fails. Each device read
is bounded by two seconds; maximum 16 local mapping entries. It will not generate
a sample on protocol failure, expired authorization or missing approved mapping.
The queue capacity protects stored data; the worker never generates actuator output.

Acceptance: independent Python TCP server accepts only one specific Modbus input
register request, returns a known fixture value, then the real Rust library
scales and queues that observation while TLS is unavailable. Reconnection
uploads it through the .NET API to PostgreSQL. The continuous service fixture
also runs while disconnected and persists a second sample, then verifies upload
after restart. Fixture provenance remains distinct from measured equipment.

Pending: OPC UA, MQTT, selected Modbus RTU device profile, multi-register/data
type profiles, scheduling/fairness and operational queue capacity review;
equipment-specific site/device validation. Do not represent other protocol
registry entries as implemented clients.
