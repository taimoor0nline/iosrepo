# Industrial retrofit scope and acceptance

## Commercial product boundary

| Segment | Candidate monitoring offer | Equipment-dependent follow-on |
|---|---|---|
| Manufacturing | Existing motor, conveyor or production-cell monitoring; events, availability, preventive inspection | Approved non-safety machine functions on a commissioned cell |
| Construction | Hydraulic/equipment health, operating hours, camera and diagnostic review | Selected OEM-supported remote/assisted functions on commissioned equipment |
| Mining | Fixed conveyors, pumps and condition-monitoring points | Only selected approved mobile or stationary equipment after site engineering review |
| Oil and gas | Non-safety-critical asset monitoring and approved isolated inspection robotics | Project-specific non-safety automation; existing DCS/PLC and safety systems retain authority |
| Research/education | Open robot kits, local rig integration and Simvora virtual training | Selected bench profiles after independent safety review; ODRI is a reference, not the product limit |

Sell retrofit assessments, gateway installation, monitoring/dashboard integration, engineering configuration, maintenance/diagnostic integration and separately commissioned automation services. Treat exact models, operational ranges, interfaces, equipment access and procurement as customer-specific. Initial market entry: one stationary read-only asset at a safe authorized test site; do not start with a fleet of mobile excavators.

## Connectivity strategy

Use a typed adapter/capability contract with scheme, vendor/profile revision, channel semantics, units, quality, timing, authorization and verification status. Read-only and command-capable adapters are distinct, with deny-by-default permissions and configuration.

| Interface family | Route to support |
|---|---|
| OPC UA | Read-only browse/selected tag reads/subscriptions through approved supported interface |
| Modbus TCP/RTU | Read-only documented data points using approved library/gateway; never infer maps from responses |
| MQTT | Authorized telemetry ingest through authenticated access and declared topics/schema; not a safety channel |
| CAN/CAN-FD, SAE J1939 | OEM-approved documented capability and interface selection; passive/read-only first; no guessing control frames |
| EtherNet/IP, PROFINET, EtherCAT, vendor buses | Prefer approved OEM or industrial gateway integration; prioritize exact customer equipment rather than universal driver rewrites |
| Analog/Discrete I/O, sensors | Approved PLC/remote I/O modules or measurement gateways; no direct application output to hazardous machinery |
| Serial/USB, ROS 2, open robot interfaces | Authorized bench or robot-specific adapters; no assumption of industrial safety capability |
| Video/perception | Authorized read-only stream/provider integration; advisory only unless independently validated for a specific operational function |

For each proposed adapter record: vendor/model/firmware, actual scope, approved documentation, test environment, credentials ownership, library/dependency license and validation outcome. Support is per verified capability, not just a protocol name. Simulation input adapters and offline capture imports are not operational machine connectivity. Reuse authorized existing services/definitions through stable interfaces; qualify any extracted code and its rights. Do not create a competing simulator, digital-twin solver, training or AI training engine.

## Commissioning and responsibility

1. Owner/engineer agrees scope, authorized data and machine interface; complete asset documentation and modification assessment.
2. Read-only site connection reviewed for OT security, network segregation and safe measurement installation. Keep existing PLC/ECU, interlocks and safety system independent; no bypasses or unauthorized probing.
3. Validate observed identity, units, data provenance, accuracy, freshness, fault handling and disconnect behavior; mark stale, missing, synthetic and measured data separately.
4. For physical control, obtain manufacturer interface/permission, qualified engineering risk assessment and equipment-specific validation plan; restrict controls to approved functions and verified versions. Independent protective systems and the local responsible operator retain authority. Do not equate middleware alone with a safety function.
5. Only qualified site personnel may authorize powered tests after required safeguards are independently verified. Record commissioning, acceptance, training, incident/rollback process, modification control and support responsibilities. No field commands without documented approval.

## Standards reference screen

Applicable standards, editions, local legislation and approvals must be determined by qualified machinery/OT engineers for the actual site and equipment; this is a reference list, not a standard interpretation, certification or jurisdictional compliance claim.

- [ISO 12100:2010](https://www.iso.org/standard/51528.html): machinery risk assessment and reduction (verify current applicable edition at commissioning).
- [ISO 13849-1:2023](https://www.iso.org/standard/73481.html): design of safety-related control-system parts.
- [ISO 15817:2012](https://www.iso.org/standard/46237.html): remote operator controls for earth-moving machinery.
- [ISO 17757:2019](https://www.iso.org/standard/76126.html): autonomous/semi-autonomous earth-moving and mining machinery; autonomy is not MMP scope.
- [NIST SP 800-82 Rev. 3](https://csrc.nist.gov/pubs/sp/800/82/r3/final): OT security reference, including performance, reliability and safety considerations.

No claim of compliance, PL/SIL rating, hazardous-area approval, aviation approval or manufacturer certification. SIS/ESD, critical load handling, personnel protection and autonomous heavy machinery remain outside monitoring-only scope; do not replace certified control/safety equipment. Engage manufacturer, qualified site engineering and appropriate authorities where required before sale, installation or operating changes.
