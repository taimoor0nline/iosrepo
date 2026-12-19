# Kinetvora — MMP development roadmap

30 planned batches; 0 accepted. Existing planar kinematics is a prototype, not a completed batch. Each batch uses a dedicated feature branch and requires recorded local test evidence before acceptance. No GitHub Actions. Hardware-dependent gates remain blocked until equipment is available. Scope is selected supported hardware, not full parity with every upstream project.

## Foundation

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R01 | Audit upstream revisions, licenses and hardware BOM; document architecture and boundaries | Approved provenance inventory and architecture decisions | Planned |
| R02 | Build .NET Clean Architecture, PostgreSQL persistence and migrations | Architecture and database integration tests | Planned |
| R03 | Define Rust workspace, typed units, robot state and command contracts | Contract and numerical tests | Planned |
| R04 | Build Next.js TypeScript operator workspace and design system | Accessible connected UI and browser tests | Planned |
| R05 | Implement standalone identity and CorePlatform adapter boundary | Local authorization and integration contract tests | Planned |

## Universal hardware

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R06 | Implement hardware lifecycle and controller interfaces inspired by ROS 2 Control | Lifecycle and fault tests | Planned |
| R07 | Implement serial, USB and CAN/CAN-FD transport adapters | Packet fixtures and loopback tests | Planned |
| R08 | Implement ESP32 gateway and device discovery | Bench communication evidence | Planned |
| R09 | Implement smart servo driver for selected arm hardware | Real servo feedback and limits verified | Planned |
| R10 | Implement ODRI Master Board and moteus protocol adapters | Pinned upstream packet parity and bench evidence | Planned |

## Motion control

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R11 | Implement URDF model validation, forward/inverse kinematics and Jacobians | Reference vectors and unreachable-target tests | Planned |
| R12 | Implement robot-specific dynamics and gravity compensation | Reference comparison with tolerances | Planned |
| R13 | Implement bounded position, velocity and trajectory controllers | Tracking and saturation tests | Planned |
| R14 | Implement torque and impedance control for supported hardware | Instrumented actuator bench tests | Planned |
| R15 | Implement local safety supervisor, watchdogs, timing and fault recovery | Independent stop and timing evidence | Planned |

## Robot families

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R16 | Integrate selected SO-101 or OpenMANIPULATOR arm | Physical pick-and-place acceptance | Planned |
| R17 | Integrate differential-drive mobile robot | Physical motion and stop tests | Planned |
| R18 | Integrate selected robotic hand or TriFinger configuration | Repeatable manipulation tests | Planned |
| R19 | Integrate ODRI Solo12 controller and locomotion baseline | Supported hardware gait and stability evidence | Planned |
| R20 | Validate reusable modular actuator and robot configuration workflow | Reproducible assembly, BOM and calibration | Planned |

## Physical AI

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R21 | Integrate camera perception with calibrated coordinates | Measured perception accuracy | Planned |
| R22 | Implement bounded leader/follower and joystick teleoperation | Latency and disconnect tests | Planned |
| R23 | Integrate LeRobot-compatible dataset recording and export | Dataset schema and replay validation | Planned |
| R24 | Integrate externally trained policy inference with safety gating | Versioned policy and bounded execution tests | Planned |
| R25 | Integrate optional ROS 2 and external planning/navigation adapters | Interoperability and fault tests | Planned |

## Commercial readiness

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R26 | Publish versioned REST APIs and Rust/C#/Python/TypeScript client contracts | Contract tests and documented examples | Planned |
| R27 | Build telemetry, diagnostics, state viewer and recording UI | Live hardware evidence; no simulated data presented as real | Planned |
| R28 | Integrate CorePlatform product registration, entitlements and idempotent usage | Tenant-bound authorization, outage and reconciliation tests | Planned |
| R29 | Package standalone and integrated deployments with backup and security controls | Repeatable installation and recovery tests | Planned |
| R30 | Complete hardware acceptance, licensing review, documentation and MMP release gate | Signed evidence for supported hardware and both modes | Planned |

## Cross-cutting requirements

Safety is introduced before any powered motion, not deferred to R15. Use independent emergency stop, bounded commands, local watchdogs and supervised commissioning. Never place hard real-time loops in cloud or HTTP services. Local testing: cargo fmt/clippy/test, .NET build/test, TypeScript checks, Vitest/Playwright, PostgreSQL integration, protocol parity and hardware-in-the-loop. Record commit, hardware revision, test inputs, expected tolerances, actual results and blockers. No fake functionality, god classes or business logic in UI. Prefer proven dependencies over rewrites. Paid release requires verified identity, tenant isolation and commercial settlement where applicable. No simulator, general AI training engine or billing engine in scope.
