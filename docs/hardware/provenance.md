# Upstream provenance and hardware candidates

Repository review: 2026-12-20. These are reference snapshots only, not dependencies, approved imports or proven compatibility. License below is the repository-level GitHub SPDX metadata observed at review; it does not determine the license of every file or artifact. Before reuse, inspect the exact pinned file, license and notices, dependency graph, firmware, CAD/PCB, models and datasets; record attribution and distribution obligations.

| Reference | Observed branch snapshot | Repository SPDX metadata | Intended use |
|---|---|---|---|
| [open-dynamic-robot-initiative/robot_interfaces](https://github.com/open-dynamic-robot-initiative/robot_interfaces) | [d14aaf4f5704](https://github.com/open-dynamic-robot-initiative/robot_interfaces/commit/d14aaf4f5704cf2b672c4c99561ffda242bcd00b) | BSD-3-Clause | Observation/action reference |
| [open-dynamic-robot-initiative/master-board](https://github.com/open-dynamic-robot-initiative/master-board) | [574fe988270a](https://github.com/open-dynamic-robot-initiative/master-board/commit/574fe988270aa3da948484ad3fa1f15dbf8162bf) | BSD-2-Clause | ODRI controller reference; extension |
| [open-dynamic-robot-initiative/open_robot_actuator_hardware](https://github.com/open-dynamic-robot-initiative/open_robot_actuator_hardware) | [66af1522b4fb](https://github.com/open-dynamic-robot-initiative/open_robot_actuator_hardware/commit/66af1522b4fba0ec4a1d7790e66f5e4652208d30) | BSD-3-Clause | Modular actuator reference; extension |
| [ros-controls/ros2_control](https://github.com/ros-controls/ros2_control) | [b0f7c54e826e](https://github.com/ros-controls/ros2_control/commit/b0f7c54e826e6718c491160cc824225021961698) | Apache-2.0 | Device lifecycle and controller interface reference |
| [huggingface/lerobot](https://github.com/huggingface/lerobot) | [7b8becc3678c](https://github.com/huggingface/lerobot/commit/7b8becc3678ce997f3ed942d2f46db538642b266) | Apache-2.0 | External datasets and teleoperation interface |
| [TheRobotStudio/SO-ARM100](https://github.com/TheRobotStudio/SO-ARM100) | [141aea7bcac2](https://github.com/TheRobotStudio/SO-ARM100/commit/141aea7bcac2744d92998e30268c413202a56f96) | Apache-2.0 | Optional bench arm BOM and model reference |
| [espressif/esp-idf](https://github.com/espressif/esp-idf) | [d56cde364e78](https://github.com/espressif/esp-idf/commit/d56cde364e78001559e8c413416f38018627432e) | Apache-2.0 | ESP32 firmware ecosystem reference |
| [mjbots/moteus](https://github.com/mjbots/moteus) | [dfd74db65ce3](https://github.com/mjbots/moteus/commit/dfd74db65ce33b8e8a7bd9c37afc32e2ed7a1fe5) | Apache-2.0 | CAN-FD actuator reference; extension |
| [ROBOTIS-GIT/open_manipulator](https://github.com/ROBOTIS-GIT/open_manipulator) | [9d66eee9d563](https://github.com/ROBOTIS-GIT/open_manipulator/commit/9d66eee9d563c30df8776dff8681d80279d877e1) | Apache-2.0 | Alternative arm reference |
| [moveit/moveit2](https://github.com/moveit/moveit2) | [5e6b33ae8f69](https://github.com/moveit/moveit2/commit/5e6b33ae8f6907d3c1629600e4655850ee320078) | BSD-3-Clause | Optional external planning adapter reference |
| [ros-navigation/navigation2](https://github.com/ros-navigation/navigation2) | [098196f87958](https://github.com/ros-navigation/navigation2/commit/098196f87958a6d36c872347c106d870bc5114d1) | NOASSERTION | Optional navigation adapter reference |

Nav2 has no blanket SPDX assertion in the retrieved metadata. Resolve file-specific rights before incorporating it. The AxonForge repository has no root license at the reviewed main revision; owner must approve distribution terms before public release. The working brand requires independent clearance.

## Optional research/isolated bench hardware candidates

### SO-101 arm

Reference: [SO-101 BOM at the pinned revision](https://github.com/TheRobotStudio/SO-ARM100/blob/141aea7bcac2744d92998e30268c413202a56f96/README.md#sourcing-parts). For the one-follower-arm configuration, the source lists six STS3215 C001 1/345 gear servos. The candidate inventory includes the control board, USB cable, compatible power supply, printed arm components, mechanical fasteners, mount/clamp and supervised safety/bench equipment. Select the exact kit/voltage/firmware and verify the complete BOM and electrical specifications before ordering or developing an actuation driver. Optional leader arm has different servo gear variants; do not assume interchangeability.

### ESP32 differential-drive rover

Candidate, not a validated BOM: one ESP32 development board (model/revision to be selected), two independently driven motors with encoders, matching motor driver, chassis/wheels/caster, intended distance/IMU sensors, compatible protected power supply and shutdown/bench equipment. Determine pin assignments, rated voltage/current, protocol, processor and firmware revision after actual hardware selection; no powered motion until verified safety integration.

### Extensions

ODRI Solo12/Master Board, moteus, robotic hand and advanced torque control remain later hardware targets. Pin references now; do not purchase or import until the supported profile and applicable licenses are confirmed.

## Existing third-party dependencies

The prototype declares axum 0.8, serde 1, tokio 1 and test packages Microsoft.NET.Test.Sdk 17.14.1, xunit 2.9.3 and xunit.runner.visualstudio 3.1.1. No Cargo.lock is tracked on the audited baseline. Resolve and lock dependencies, audit transitive license/security metadata and generate release inventory as part of implementation/release. No upstream source, CAD or firmware is identified in the present robotics tree.

## Blocking validation gates

- Owner approves distribution terms and working name clearance before release.
- Actual purchased hardware model, revision, full BOM, protocol, electrical/mechanical limits and wiring sign-off before device-specific implementation and acceptance.
- Record independent local stop, watchdog, limit and fault tests before powered motion.
- Review imported asset-specific licenses and record notices before reuse.

## Industrial candidate equipment inventory

The initial monitoring target is one authorized stationary motor/pump or conveyor measurement point, not an operational heavy mobile machine. Candidate categories only: approved industrial edge computer/gateway, approved OEM/PLC/SCADA read-only data interface, authorized sensors/measurement exports if applicable, permitted site network and power/enclosure provision reviewed by qualified site personnel. Equipment, protocol, documentation, exact BOM, cost and supplier are undecided. Verify applicable approvals and environmental suitability (including hazardous areas as applicable); do not order components or connect equipment from this generic inventory. Later OEM-approved function access, local controls and safety design are equipment-specific engineering tasks. See the [industrial retrofit scope](../planning/industrial-retrofit-scope.md).
