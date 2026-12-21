# INT-01 through INT-25 software validation

21 December 2026 · AxonForge baseline `80b56a6` plus this change

All 25 batches received local software coverage. The named suites passed 149 .NET tests, 43 web unit tests, 89 Python tests, 26 Rust tests and 18 Playwright scenarios (17 specifications and the SSO fixture). The Python count includes 33 integration, 3 desktop, 24 deployment, 3 embedded and 26 release QA tests. Repeated runs, individual assertions and the extra drills below are excluded from those counts.

The Next.js production build, TypeScript, lint and .NET build passed. The browser run used disposable PostgreSQL 16.2 storage with the restricted application role, a local API and synthetic accounts. The connected catalog test alone enabled a development-only loopback Studio provider. Browser layout checks covered 37 signed-in routes at 360, 768, 1024 and 1440 pixels. The separate SSO check used a local provider and exchange fixture.

| Batch | Passing software checks |
| --- | --- |
| INT-01 | Directory and workspace isolation, OAuth PKCE, invalid state, strict session cookies, clean landing URL and refresh without replay |
| INT-02 | Usage readback, missing and conflicting receipts, duplicate prevention, expiry and credential rotation |
| INT-03 | Two STARTTLS messages, one-use recovery and replay rejection on a local mail server |
| INT-04 | Signed test packages, tampering and rollback checks, installed Linux debug CLI and GUI smoke test, Windows package format only |
| INT-05 | Both five-service Compose configurations rendered, required inputs enforced, both API host modes started with restricted credentials |
| INT-06 | Virtual USB and HID discovery, collection filtering and report bytes |
| INT-07 | Bluetooth HID fixture, transport mismatch, disconnect and timeout handling |
| INT-08 | Modbus RTU on a pseudo-terminal, signed decoding, CRC and stale revision rejection |
| INT-09 | Read-only Modbus TCP and encrypted OPC UA, pinned peer and disconnect checks |
| INT-10 | Local MQTT over TLS, correct topic, replay rejection, QoS 1 and non-retention |
| INT-11 | Catalog scope, capability gating, pagination, token rotation and standalone fallback |
| INT-12 | Launch, unreleased run refusal, one immutable draft on duplicate import, preserved failed outcome and byte-exact export |
| INT-13 | ESP32-C3 compile and link, 1,024 synthetic samples through the actual observer loop and serial decoder |
| INT-14 | Pico and Nucleo-F401RE compile and link, 2,048 samples, rollover and invalid streams |
| INT-15 | ROS 2 Jazzy delivery and shutdown on two rclpy versions, local MQTT relay, nonfinite input rejection |
| INT-16 | Read-only acquisition, lost acknowledgment recovery and 45 queued samples drained in groups of 40 and 5 |
| INT-17 | Generated frames, exposure limits, model and consent rules and external inspection report custody |
| INT-18 | OEM type and precision preservation, independent review, export, reimport as draft and mapping changes |
| INT-19 | Synthetic bench report boundaries, rejected invalid provenance, atomic import and exact bytes |
| INT-20 | Synthetic HIL failure retained, decimal precision, linked case revisions and reviewer separation |
| INT-21 | 480 local HTTP requests across 160 assets, two tenants and 12 workers. No unexpected responses. p95 was 65.81 ms |
| INT-22 | Rate limits, four dependency scans, notice inventory, rejection of filtered or inconsistent NuGet evidence |
| INT-23 | Pilot onboarding, support events, resolution and five virtual authority scenarios |
| INT-24 | Synthetic site report, stale evidence checks, independent review, blocked acceptance and handover export |
| INT-25 | Local PostgreSQL backup and restore, 37 migration identifiers, 40 public tables, corruption and altered evidence rejected |

## Repeating the added checks

- Run `npm run test:browser` under `web` with the existing disposable browser setup. The runner isolates the Studio simulator from the standalone cohorts. Run `node scripts/sso-browser-fixture.mjs` separately. Both accept `PLAYWRIGHT_CHROMIUM_EXECUTABLE`.
- Run `python3 tests/embedded/test_firmware_replay.py -v` on Linux with a C++11 compiler. It uses synthetic serial input. No development board is needed.
- Run `python3 tools/integration/ros2_roundtrip.py` with ROS 2 Jazzy active and `python3 -m unittest discover -s tools/qa -v` for the release checks.

## Remaining acceptance

No physical equipment or production services were used. The synthetic bench, HIL and site reports exercised the import rules only. Studio release SQL passed 32 local database assertions against fixture tables. Full Studio hosting, live identity, entitlements and invoice reconciliation are pending. Docker Compose was rendered and the API tested directly. Running containers, production load and failover, Windows installation, trusted signing, physical tests, customer mappings, site approval and vision accuracy remain open. The dependency scans reported zero findings. Independent security and license review is still required, including six gateway and 49 desktop package entries without packaged notices. These lists can overlap.
