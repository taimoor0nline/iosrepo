# R07 — MQTT and approved protocol gateways

Native MQTT v3.1.1 read-only subscriber uses `rumqttc` 0.24.0 (Apache-2.0; https://docs.rs/crate/rumqttc/0.24.0). The one-shot `collect` command accepts a fresh non-retained JSON sample per source. The continuous `run` command keeps a subscription for each approved broker mapping across management cycles, with exact topic and normalized fields `observedAt`, `value`, `quality`, `unit`. No MQTT publish or write function is exposed. Approved channel lease/revision, source kind, unit and interval remain authoritative. Configuration never comes from a browser or upstream payload.

For an operator-owned MQTT mapping use `protocol: "mqtt"`, the existing sourceRef/sourceKind/endpoint/unit fields, and `broker: {"topic":"site/fixture/temperature","clientId":"axonforge-fixture"}`. Fixture endpoints must be loopback. Measured mappings require a private absolute PEM `caFile` and a private absolute JSON `credentialsFile` containing username/password, a certificate valid for the broker IP, and broker ACL permitting subscription to only the authorized topic. No credentials are logged. Topics cannot include wildcards or system topics.

OPC UA and Modbus RTU channels may use the same normalized interface via an independently approved plant gateway, with `protocol: "opc-ua"` or `"modbus-rtu"` and explicit `broker.gatewayReference`. This implementation does not include or certify a native OPC UA or serial RTU driver. The selected gateway must perform read-only acquisition and map its documented units/time/quality, with OEM authorization. This is not automatic support for arbitrary protocol devices. Actual broker/bridge interoperability, security, performance and simulator/physical acceptance are deferred to consolidated validation. Native multi-register and device-specific profiles remain gated.

## Continuous collection (INT-31–32)

Each local mapping is identified by the exact pair `(protocol, sourceRef)`.
Broker client IDs must be unique per endpoint. Failed source reads are
reported independently; a one-shot invocation continues other approved
sources before returning a failure status. Shared authorization or persistence
failures remain fail-closed.

During normal `run`, the agent processes broker messages during the 30-second
collection window, while direct Modbus polling remains once per management
cycle. A session retains its connection across windows where the approved
channel is unchanged. Management-plane calls temporarily pause collection;
a lost broker connection is retried with a fresh subscription and protected
credential files. Changed or expired authorization destroys the associated
subscription and any transient envelopes before another collection window.
The collector uses four transient envelopes per mapping, with a total of no
more than 16 local mappings. Overload is reported, not silently treated as
durable delivery; interval-filtered and overflow samples may be discarded.
There is no promise of lossless broker ingestion during disconnection or
backpressure. Retained messages, unexpected topics, invalid payloads and
replays cannot bypass the existing approved sampling and queue controls.
