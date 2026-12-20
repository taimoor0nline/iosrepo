# R10 — browser virtual controller training

An authenticated internal registry reader can rehearse controller inputs from
virtual browser sliders or a standard-mapped USB/Bluetooth gamepad recognized
by their browser. The Gamepad API requires browser/device/operating-system
support, a visible focused tab and user interaction. It does not establish
support for proprietary industrial remotes, RF receivers, arbitrary USB/HID,
ESP32 firmware or PLC control. No direct device adapter or remote control path
is created. This is not a second physics engine.

The training page uses an explicit start/stop session, polls four normalized
axes and up to sixteen button states every 50 ms, and bounds recordings to 60 s
and 1,200 samples. The trace preserves monotonic elapsed offsets, start time,
input source and stop reason. Focus loss, hidden tab or controller loss ends
recording; no reconnection auto-restart. A local scrubber permits inspecting
recorded inputs; JSON download has schema version 1 and explicitly labels its
provenance `virtual-controller-training`. No device serial/identifier is exported,
no server write, no networking/command route, no measured-telemetry import,
no simulation process or actual motion is implied. Nothing is saved across
navigation; the user must export a trace before leaving. This is not an
accepted Simvora scenario/result format.

Acceptance: deterministic helper tests cover finite range normalization, standard
mapping eligibility, sample length/time bounds and trace metadata. Chromium uses
virtual controls and a mocked browser Gamepad API, checking an exported trace,
input values, disconnect, loss of focus and absence of HTTP mutations. Physical
USB/Bluetooth/controller and vendor adapter validation are separate gates.

## SaaS boundary

The web UI remains browser-based, as does the rehearsal above. Physical site
integration uses a customer-installed outbound Rust gateway with scoped identity,
approved connector configuration and read-only telemetry. Simvora and CorePlatform
remain optional external integrations. A future approved equipment-specific
control pathway must operate through the local controller/industrial safety
architecture; browser inputs and the cloud must never replace local interlocks,
stops, control loops or qualified commissioning. R16–R20 own that acceptance.

Pending R10: actual provider launch (linked upstream user/authorization),
scenario/trace exchange, approved twin capture and result retrieval. The current
provider contract does not advertise result exchange. Do not pretend this local
training trace can be imported to the provider without an agreed input contract.
