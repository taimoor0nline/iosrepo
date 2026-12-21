# INT-12–14 / INT-17–18 software integration

The monitoring MMP remains read-only. Reference hardware is for supervised,
isolated development benches only. No sensor calibration, live service, firmware
installation, device command, OEM approval, physical acceptance or commercial
release is implied.

## INT-12: Simvora Studio launch

The provider's existing v1 capability and POST /launches contract in
`taimoor0nline/oil-gas-simulation` main is used without embedding the simulator.
Enable `Simvora__LaunchEnabled=true` only together with existing catalog settings;
add `Simvora__Mappings__0__ExternalOrganizationId` for the pre-linked organization.
Studio must explicitly link the integration client and AxonForge actor UUID
(as external user ID) to a permitted Studio user. Use the same approved HTTPS
origin for provider API and browser launch; the mounted credential must have
provider launch scope. The signed-in user requires registry.read and
kinematics.use, and must still sign into Studio. Tickets are one-time in Studio;
AxonForge accepts only same-origin, short-lived ticket URLs and does not cache them.

The provider currently advertises results=false. Existing scoped external
simulation result import remains the only supported exchange. Live provider result
retrieval requires a provider-owned contract, not a guessed endpoint.

## INT-13/14: named firmware references

`firmware/observer/platformio.ini` pins PlatformIO platforms for
Espressif ESP32-C3-DevKitM-1 (GPIO0), Raspberry Pi Pico (A0), and ST Nucleo-F401RE
(A0). These are reference choices, not a customer device selection. Firmware
samples one raw 10-bit ADC input per second, transmits versioned frames with
sequence and CRC, and has no input command handler or actuator outputs.
The Rust CPU diagnostic fixture is retained separately.

On an isolated development machine with PlatformIO Core 6.1.18, run
`pio run -d firmware/observer` from the repository root. Append `-e pico`,
`-e nucleo_f401re` or `-e esp32c3` to build one target. Record the resolved
dependencies with `pio pkg list -d firmware/observer`. The registry no longer
lists Raspberry Pi platform 1.16.0 or the Arduino STM32 4.20900.x framework
required by ST STM32 platform 19.0.0.

All three builds compiled and linked locally on Linux x86-64 with PlatformIO
Core 6.1.18 on 2026-12-21. These are the resolved package versions for that run.

| Environment | Platform | Arduino framework package | Compiler package |
| --- | --- | --- | --- |
| `esp32c3` | `espressif32@6.10.0` | `framework-arduinoespressif32@3.20017.241212+sha.dcc1105b` | `toolchain-riscv32-esp@8.4.0+2021r2-patch5` |
| `pico` | `raspberrypi@1.17.0` | `framework-arduino-mbed@4.3.1` | `toolchain-gccarmnoneeabi@1.90201.191206` |
| `nucleo_f401re` | `ststm32@19.7.1` | `framework-arduinoststm32@4.21200.0` | `toolchain-gccarmnoneeabi@1.120301.0` |

The Pico SDK's `addressmap.h` emitted an ignored-qualifiers warning. The
Nucleo build used CMSIS 6.3.0 and CMSIS-DSP 1.16.2. No board was connected
or flashed during these checks.

CI must compile all three before treating this as a board-build-verified
candidate. Do not use an upload target during software verification. Review
the external Arduino core and toolchain licenses before distributing artifacts.
Board definitions: [ESP32-C3](https://docs.platformio.org/en/latest/boards/espressif32/esp32-c3-devkitm-1.html),
[Pico](https://docs.platformio.org/en/latest/boards/raspberrypi/pico.html),
[Nucleo](https://docs.platformio.org/en/latest/boards/ststm32/nucleo_f401re.html).

On an approved, isolated Linux test bench, an operator can run:

```sh
python3 tools/integration/embedded_observe.py --device /dev/serial/by-id/APPROVED_DEVICE --board pico --samples 60
```

It validates the board identity label, CRC, monotonic sequence and counts,
fails closed on gaps/restarts/invalid frames, and outputs local receipt-time
uncertain `count` JSONL. A board label and CRC do not authenticate hardware.
Use the existing MQTT relay with an approved exact topic, matching count unit,
TLS and dedicated credentials; only an approved gateway may ingest.
Opening serial devices may affect modem lines at OS/USB-driver level; never
connect to installed machinery or a controller's operational bus in this phase.
Pin compatibility, input conditioning, calibration, flashing/recovery and
electrical safety remain supervised hardware tasks.

## INT-17: local camera exposure provider

`tools/integration/camera_inspect.py` uses a fixed Linux V4L2/ffmpeg capture
(640x480 input, one 320x240 8-bit grayscale frame). It requires a service-owner-only
configuration file, explicit consent with a UTC expiry, exact project and equipment
profile revision, stable camera by-id path and explicit exposure limits. It emits
the existing v1 inspection result manifest for manual import and independent
review. A pass/fail is exposure only, not recognition, defect detection or
equipment acceptance. No frame is written to disk, transmitted or retained by
the adapter; the manifest contains the frame digest and exposure statistics,
not the image. The digest is not proof of independent image retrieval.
Example config shape (replace values with approved identifiers and current expiry):

```json
{
  "device": "/dev/v4l/by-id/usb-APPROVED_CAMERA-video-index0",
  "projectId": "11111111-1111-1111-1111-111111111111",
  "profileRevision": "22222222-2222-2222-2222-222222222222",
  "cameraId": "approved-camera",
  "consentReference": "approved-consent",
  "consentUntil": "2027-01-01T00:00:00Z",
  "captureAllowed": true,
  "maxDarkPercent": 10,
  "maxBrightPercent": 10
}
```

Config must be an absolute private regular file owned by the executing service,
mode 0600. Use `python3 tools/integration/camera_inspect.py --config /absolute/private/config.json`.
Import the explicitly retained JSON through the existing inspection result
workflow. Site camera driver/format compatibility, physical privacy, consent,
and any third-party machine-vision/defect model remain approval-dependent.

## INT-18: exact OEM Modbus identity and revision binding

Existing native Modbus TCP local mappings support optional `oem`:
```json
{
  "channelId": "11111111-1111-1111-1111-111111111111",
  "approvedRevision": "22222222-2222-2222-2222-222222222222",
  "vendor": "EXACT-DEVICE-REPORTED-VENDOR",
  "productCode": "EXACT-DEVICE-REPORTED-PRODUCT",
  "firmwareRevision": "EXACT-DEVICE-REPORTED-REVISION",
  "manualReference": "APPROVED-OEM-MANUAL-REVISION"
}
```

When present, the adapter requires the current signed channel lease to match
exact channel and approval revision. Before each configured register read, it
requests basic read-only device identification (Modbus Application Protocol
v1.1b3 section 6.21, function 43/14); verifies the exact vendor, product and
revision; rejects malformed/partial/mismatched responses and returns no sample
on failure. Values have uncertain quality. Existing mappings remain compatible.
No guessed register maps, discovery scanning, generic device writes or firmware
updates were added. The identity response is not cryptographic authentication;
the site owner must approve isolated network, model, firmware and exact register,
format, scale and documentation. Devices not implementing basic identification
need a specifically reviewed adapter. No manufacturer equipment model or mapping
has been selected by the customer.
