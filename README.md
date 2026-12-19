# AxonForge

Standalone robotics engineering and physical robot management platform.

AxonForge owns robot models, hardware interfaces, calibration, local control, safety, diagnostics and robotics workflows. CorePlatform provides optional SaaS identity, tenant and entitlement integration. Simvora and other external simulators remain separate products. AxonForge does not build a general-purpose simulation or billing engine.

## Status

The current implementation is a planar two-link kinematics calculation served by a Rust HTTP process and an ASP.NET Core API. It does not connect to or operate physical robots. The web UI, persistence, identity and hardware support are planned, not implemented.

## Technology

- Rust: local robotics runtime, protocols and numerical algorithms.
- ASP.NET Core / .NET 10, EF Core and PostgreSQL: application services and persistence.
- Next.js, React, TypeScript and Tailwind CSS 4: planned operator and administration UI.
- REST/OpenAPI and WebSocket/SignalR: application integration and telemetry.
- ROS 2 and CorePlatform: optional adapters, not runtime dependencies.

## Run the prototype

Requires Rust stable and .NET 10 SDK. Run each service in a separate terminal:

~~~sh
cargo run --manifest-path native/Cargo.toml
dotnet run --project src/Robotics.Api --urls http://localhost:5080
~~~

~~~sh
curl -X POST http://localhost:5080/kinematics/forward -H 'Content-Type: application/json' -d '{"link1":0.12,"link2":0.1,"shoulder":0,"elbow":0}'
~~~

Lengths are metres, angles radians. Expected x=0.22, y=0. The Rust service binds to loopback port 5081. ROBOTICS_ENGINE_URL configures the API engine address. Both services are for local development only.

## Tests

~~~sh
cargo test --manifest-path native/Cargo.toml
dotnet test tests/Robotics.Tests
~~~

## Development

- [MMP roadmap](docs/ROADMAP.md)
- [System architecture](docs/architecture/system-architecture.md)
- [UI and data grid standards](docs/standards/ui-ux-standards.md)
- [API and persistence standards](docs/standards/api-standards.md)
- [Upstream and hardware inventory](docs/hardware/provenance.md)
- [Development rules](AGENTS.md)
- [Migration notes](docs/migration.md)

AxonForge is the working product name, pending name clearance. No upstream source or hardware assets are incorporated. See the provenance inventory for release and hardware validation gates.
