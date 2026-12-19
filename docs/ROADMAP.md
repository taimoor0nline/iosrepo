# AxonForge — MMP roadmap

15 delivery batches. This consolidates the prior 30-batch detailed roadmap into a focused MMP for an SO-101 arm and an ESP32 mobile rover. The previous detailed milestones are mapped below, not represented as implemented. ODRI-inspired quadrupeds, robotic hands and advanced torque/dynamics are extensions unless expressly promoted after hardware selection.

## Foundation

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R01 | Repository audit, working brand, product boundaries, upstream candidate inventory, shared standards and MMP scope | Verified baseline, pinned references, architecture/standards and tracked hardware/license blockers | Documentation delivered; external gates tracked |
| R02 | .NET domain/application/infrastructure/API foundation, PostgreSQL migrations, audited persistence, pagination/filter/sort contract | Build, migration and database integration tests; scoped audit/date/user filter tests | Planned |
| R03 | Standalone authentication, users, roles/custom permissions, sessions, user administration APIs | Authentication, role/permission, token/session and audit tests | Planned |
| R04 | Next.js/React/TypeScript/Tailwind 4 shared shell, grids, date ranges, icon actions, forms/modals and accessible UI | Real connected modules, typecheck, lint, unit and browser tests | Planned |
| R05 | Organizations, teams, projects/workspaces, tenant isolation and CorePlatform identity/tenant adapter | Isolation and provisioning contract tests; standalone works independently | Planned |

## Robotics engineering

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R06 | Rust runtime contracts and typed units, device registry, lifecycle, serial/USB/CAN transport abstractions | Numerical/contract, lifecycle and transport fixture/loopback tests | Planned |
| R07 | Robot models, joint limits, forward/inverse kinematics, trajectories and bounded position/velocity interfaces | Reference-vector, invalid target and bounded trajectory tests | Planned |
| R08 | Selected device drivers, calibration, watchdog, fault recovery, local safety and independent emergency stop integration | Protocol parity, fault/timeout and isolated bench evidence before powered motion | Planned |

## Physical robotics

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R09 | SO-101 profile, real servo feedback, joint calibration and manipulation | Selected arm revision validated on bench with physical motion and stop tests | Planned |
| R10 | ESP32 mobile rover, device discovery, drive/sensor interfaces | Selected board/motor/sensor revisions; supervised drive and stop tests | Planned |
| R11 | Bounded teleoperation, cameras and external perception/policy integration; LeRobot-compatible recording where applicable | Latency, disconnect, calibration, dataset compatibility and bounded execution tests | Planned |

## Operational and commercial readiness

| Batch | Scope | Acceptance evidence | Status |
|---|---|---|---|
| R12 | Telemetry, diagnostics, recordings, robot state viewer and operating dashboards | Real measurements, replay, fault indicators and responsive UI | Planned |
| R13 | Versioned REST APIs/SDK contracts, ROS 2 optional adapters, Simvora integration and CorePlatform entitlements/usage | Contract, tenant, outage, idempotency and interoperability tests | Planned |
| R14 | System settings, activity audit, security hardening, Docker, backup/restore and deployment | Repeatable standalone/integrated installation, migration and recovery evidence | Planned |
| R15 | Regression, selected hardware validation, licensing, documentation and MMP acceptance | Recorded acceptance evidence; no outstanding release-blocking safety/security/license issues | Planned |

## Traceability to the previous 30 detailed batches

The former roadmap remains in the docs/kinetvora-roadmap branch. The following mapping retains its intent without implying parity with every reference project.

| Earlier detailed batches | New ownership |
|---|---|
| 01 | R01 |
| 02 | R02 |
| 03, 06, 07 | R06 |
| 04 | R04 |
| 05 | R03, R05 |
| 08 | R10 |
| 09 | R08, R09 |
| 10 | Protocol design R06/R08; full ODRI/moteus hardware adapters extension |
| 11, 13 | R07 (URDF/model validation and bounded motion for selected hardware) |
| 12, 14 | Advanced dynamics/torque/impedance extension; do not claim support in MMP |
| 15 | R08; safety applies before any movement in every batch |
| 16, 17 | R09, R10 |
| 18, 19 | Robotic hand/TriFinger and Solo12 locomotion extension |
| 20 | R09/R10 reusable supported hardware configuration, R15 validation |
| 21–24 | R11 |
| 25, 26, 28 | R13 |
| 27 | R12 |
| 29 | R14 |
| 30 | R15 |

## Release rules

Every batch uses a dedicated branch and requires relevant actual evidence before acceptance. Maintain professional code, shared UI components, compact alignment, date-range filters, icon actions, audit metadata and server-side pagination per the [UI](standards/ui-ux-standards.md) and [API](standards/api-standards.md) standards. Run build, unit, integration, lint and browser/security checks as appropriate. Retain existing CI and local testing. Record skill/equipment gaps separately rather than presenting them as success.

No new general physics simulator, general AI model training system, duplicate SaaS/billing engine or native mobile application in MMP. Hardware-dependent work cannot claim readiness without physical validation. Track reference revisions and rights; do not distribute uncleared assets. A working numerical prototype alone is not a production robotics capability.
