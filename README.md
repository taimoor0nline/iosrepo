# Kinetvora

Universal Robotics & Physical AI Platform

Kinetvora is an independent Rust-first physical robotics control platform, with a Next.js/TypeScript operator UI and ASP.NET Core/.NET 10 application services using Clean Architecture, EF Core and PostgreSQL. The name is provisional pending trademark clearance.

## Product boundaries

- Physical robot interfaces, motion control, actuators, embedded devices, safety, calibration, diagnostics, teleoperation and physical AI integration belong here.
- CorePlatform owns SaaS subscriptions, billing, packages and commercial entitlements. Integrate via its existing versioned REST product integration process; no shared database or duplicate billing engine.
- Simvora owns general numerical simulation and AI/ML computation. Simulation Studio owns virtual experiments and education. Neither is a runtime dependency. Optional external test adapters may be added without coupling repositories.
- No new general-purpose simulator, physics engine, VR platform or general AI training engine. A live 3D state viewer is not a simulator.

## Deployment modes

Standalone: local identity, permissions, configuration, PostgreSQL and Rust runtime; no CorePlatform required.
Integrated SaaS: CorePlatform-backed product entitlements and usage via secured server-side REST APIs; local edge runtime retains hardware control and safe-stop authority. Verify tenant mapping, identity federation and commercial settlement before paid release. No cloud dependency for hard real-time loops.

## Upstream references

- [ROS 2 Control](https://github.com/ros-controls/ros2_control): hardware abstraction and controller lifecycle.
- [ODRI](https://github.com/open-dynamic-robot-initiative): dynamic robotics, modular actuators and Master Board.
- [LeRobot](https://github.com/huggingface/lerobot): teleoperation, datasets and physical AI.
- [moteus](https://github.com/mjbots/moteus): brushless motor control and CAN-FD.
- [OpenMANIPULATOR](https://github.com/ROBOTIS-GIT/open_manipulator): robotic arms.
- [MoveIt 2](https://github.com/moveit/moveit2) and [Nav2](https://github.com/ros-navigation/navigation2): optional planning/navigation adapters.

References are not claims of implemented compatibility. Audit pinned software, firmware, CAD, PCB, datasets and model licenses before reuse. Retain proven firmware and libraries where appropriate.

## Current status

Initial prototype only: Rust HTTP planar two-link forward kinematics and .NET API. No physical hardware driver, Next.js UI, PostgreSQL integration or upstream migration is implemented yet. Tests exist but execution has not been verified.

## Run the existing prototype

Requires Rust stable and .NET 10 SDK. In separate terminals:

```sh
cargo run --manifest-path native/Cargo.toml
dotnet run --project src/Robotics.Api --urls http://localhost:5080
```

```sh
curl -X POST http://localhost:5080/kinematics/forward -H 'Content-Type: application/json' -d '{"link1":0.12,"link2":0.1,"shoulder":0,"elbow":0}'
```

Lengths in metres, angles in radians. Expected x=0.22, y=0. Rust binds to 127.0.0.1:5081; ROBOTICS_ENGINE_URL overrides the API engine address. Local development only.

```sh
cargo test --manifest-path native/Cargo.toml
dotnet test tests/Robotics.Tests
```

## Development

See [30-batch MMP roadmap](docs/ROADMAP.md) and [migration notes](docs/migration.md). Use dedicated feature branches, professional commit messages, clean architecture, SOLID, TDD, accessible UI and local validation. No GitHub Actions. No physical operation until independent safety and hardware acceptance gates pass.
