# Robotics Platform

Standalone robotics software targeting Rust for control and ASP.NET Core for application services. The first release exposes a planar two-link kinematics calculation through a Rust HTTP process and a .NET API. It does not operate physical hardware.

## Run
Requires Rust stable and .NET 10 SDK. From the repository root, run:
```sh
cargo run --manifest-path native/Cargo.toml
dotnet run --project src/Robotics.Api --urls http://localhost:5080
```
In another terminal:
```sh
curl -X POST http://localhost:5080/kinematics/forward -H 'Content-Type: application/json' -d '{"link1":0.12,"link2":0.1,"shoulder":0,"elbow":0}'
```
Lengths are metres, angles radians. Expected x=0.22, y=0. The Rust service binds to loopback port 5081 by default. The API uses ROBOTICS_ENGINE_URL to override its address. Both services are intended for local development, not public exposure.

## Tests
```sh
cargo test --manifest-path native/Cargo.toml
dotnet test tests/Robotics.Tests
```

## Upstream migration
See docs/migration.md. No hardware driver or upstream source has been ported in this release.
