# AxonForge

Standalone industrial robotics, machinery retrofit and edge automation platform.

AxonForge connects existing machinery and robots through authorized interfaces. It owns asset and retrofit engineering, industrial edge connectivity, physical observations, equipment operations, commissioning evidence and approved equipment-specific command integration. CorePlatform provides optional SaaS identity, tenant and entitlement integration. Simvora and external simulators retain virtual studies, training, digital-twin analysis and perception capabilities. AxonForge does not build another general-purpose simulator, billing engine, PLC or safety controller.

The first commercial target is a read-only monitoring and retrofit-readiness pilot for selected stationary equipment. Physical automation and teleoperation require separate equipment-specific, manufacturer-approved and professionally validated acceptance. Construction, mining, manufacturing and oil and gas are target markets, not a claim of support for every machine. Open-source arms, rovers and ODRI remain research and bench references.

## Status

The current implementation includes planar two-link kinematics served by a Rust HTTP process and an ASP.NET Core API, plus the R02 domain/application and PostgreSQL registry foundation. It does not connect to or operate physical robots. R03 adds standalone login, user and role administration, scoped service accounts, password recovery, session controls and protected asset reads. See [R03 verification and limits](docs/planning/r03-administration.md). R04 adds the shared Next.js administration UI and standalone email outbox; see [deployment and verification](docs/planning/r04-web-email.md). R05 adds deployment-managed organization/workspace provisioning, scoped customer/site/location/team directories, partner access restrictions and optional CorePlatform machine-identity integration; see [R05 setup](docs/planning/r05-workspaces.md). R06 adds scoped gateway enrollment and credential lifecycle, a signed read-only configuration contract, and a Rust Linux/Unix gateway candidate. See the [R06 guide](docs/planning/r06-edge-runtime.md) for implementation and validation limits. Hardware support remains planned.

## Technology

- Rust: local industrial edge gateway, protocol adapters and robotics runtime; use proven supported libraries or vendor gateways instead of rewriting protocols.
- ASP.NET Core / .NET 10, EF Core and PostgreSQL: application services and persistence.
- Next.js, React, TypeScript and Tailwind CSS 4: shared administration UI; later operator modules reuse it.
- REST/OpenAPI and WebSocket/SignalR: application integration and telemetry.
- OT connectivity: selected read-only OPC UA, Modbus TCP/RTU and MQTT integrations first; OEM-authorized mobile/robot interfaces later. ROS 2, Simvora and CorePlatform are optional integrations.

## Run the prototype

Requires Rust stable and .NET 10 SDK. Run each service in a separate terminal:

~~~sh
cargo run --manifest-path native/Cargo.toml --bin robotics-engine
dotnet run --project src/Robotics.Api --urls http://localhost:5080
~~~

For multiple organizations, see [workspace provisioning, linked logins, roles, asset restrictions and seats](docs/planning/organization-access.md). Platform privileges require explicit operator configuration.

First complete [database setup and local identity bootstrap](docs/api/local-identity.md), then obtain a session token through the documented login route.

~~~sh
curl -X POST http://localhost:5080/kinematics/forward -H "Authorization: Bearer $AXONFORGE_SESSION_TOKEN" -H 'Content-Type: application/json' -d '{"link1":0.12,"link2":0.1,"shoulder":0,"elbow":0}'
~~~

Lengths are metres, angles radians. Expected x=0.22, y=0. The Rust service binds to loopback port 5081. ROBOTICS_ENGINE_URL configures the API engine address. Both services are for local development only.

## Web administration

From `web/`, run `npm ci` and `npm run dev`. Set `AXONFORGE_API_URL` to the server-side API address (default loopback port 5080). Apply migrations and bootstrap identity before sign-in. Production requires HTTPS and a trusted ingress. See the [R04 deployment notes](docs/planning/r04-web-email.md) for email configuration and browser tests.

## PostgreSQL registry

See [database setup and migrations](docs/deployment/postgresql.md), [optional Kerberos authentication](docs/deployment/kerberos.md) and the [R02 registry contract](docs/api/registry-contract.md). See [local identity and administration](docs/api/local-identity.md) and the [OpenAPI contract](docs/api/registry-contract.openapi.json) for setup, administration and protected asset reads. Other registry routes remain unmapped.

## Tests

~~~sh
cargo test --manifest-path native/Cargo.toml
dotnet test tests/Robotics.Tests  # requires AXONFORGE_TEST_POSTGRES; see database setup
~~~

## Development

AxonForge is the first software delivery priority. The 24-batch roadmap preserves R01–R20 and adds physical robot engineering (R21), embedded firmware engineering (R22), industrial retrofit extensions (R23) and hardware validation/commissioning (R24). Standalone operation comes first; Simvora and CorePlatform remain optional external interfaces and are not changed by this project. Physical equipment acceptance is separate from software acceptance.

- [MMP roadmap](docs/ROADMAP.md)
- [System architecture](docs/architecture/system-architecture.md)
- [UI and data grid standards](docs/standards/ui-ux-standards.md)
- [API and persistence standards](docs/standards/api-standards.md)
- [Upstream and hardware inventory](docs/hardware/provenance.md)
- [Development rules](AGENTS.md)
- [Industrial retrofit scope and acceptance gates](docs/planning/industrial-retrofit-scope.md)
- [Migration notes](docs/migration.md)

AxonForge is the working product name, pending name clearance. No upstream source or hardware assets are incorporated. See the provenance inventory for release and hardware validation gates.
