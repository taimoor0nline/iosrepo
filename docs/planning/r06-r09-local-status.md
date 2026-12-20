# AxonForge R06–R09 local integration status

Status: local software candidates, not release acceptance. The existing R01–R05
merged work is the base. R06 through R09 are stacked dedicated batch branches;
the public repository has not received these candidates. Release gates must not
be bypassed, including explicit publication authorization, independent CI and
all relevant acceptance checks.

| Batch | Locally implemented | Open work |
| --- | --- | --- |
| R06 | Gateway identity, enrollment, signed configuration, heartbeat and revocation; Rust agent candidate | Compile the agent and run Rust/.NET HTTPS fixture and isolated reconnect tests |
| R07 | Same-site approved mapping registry, gateway-assigned read-only contracts, shared administration grid | Actual OPC UA/Modbus TCP/MQTT approved adapter libraries/gateways and independent fixtures; selected RTU profile |
| R08 | Atomic durable ingest/history, provenance, timestamp/quality validation, bounded replay window and retry deduplication, pagination/filtering | Agent spool, configurable retention and storage budgets, export/replay tools, benchmark and restart/drop tests |
| R09 | Real audited asset registration, update and archive, connected UI | Machine/model and inventory details, retrofit project revision approvals, document/SOP links, BOM and inspection/commissioning checklists |

19 of the 24 batches remain open for complete acceptance: four partial local
candidates (R06–R09), R10–R15 remaining monitoring MMP and deployment/pilot,
R16–R20 equipment-specific gated automation, R21–R24 robotics, firmware,
retrofit engineering and evidence extensions. Keep physical readiness and
software test acceptance distinct.

Existing SMTP email administration and password recovery remain available. The
disposable STARTTLS fixture delivered both messages and committed delivery status;
the recovery token was consumed once. Production mail credentials, operational
notifications and alarm policy are not represented by this fixture.

No direct industrial connector or machine actuation capability is certified.
The measured/fixture classifications are declared mapping provenance, not a
substitute for verified equipment measurements or engineering authorization.
