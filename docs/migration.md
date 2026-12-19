# Migration scope

Reference projects:
- https://github.com/open-dynamic-robot-initiative/robot_interfaces (BSD-3-Clause)
- https://github.com/open-dynamic-robot-initiative/master-board (BSD-2-Clause)
- https://github.com/open-dynamic-robot-initiative/open_robot_actuator_hardware (BSD-3-Clause)

The initial kinematics implementation is independent; no upstream code or CAD is included. Preserve upstream copyright and license notices when importing any material. Audit each dependency and hardware asset before distribution.

Next milestones: pin upstream revisions, document wire protocol, implement observation/action contracts and packet parity tests, implement read-only hardware telemetry, validate on an isolated actuator test stand before enabling motor commands. Keep motor control local and independent of HTTP. Require physical emergency stop, watchdog, limits and hardware validation before actuation.
