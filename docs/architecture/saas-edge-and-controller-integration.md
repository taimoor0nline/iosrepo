# SaaS edge and controller integration

## Deployment topology

Customers use the AxonForge browser application; CorePlatform is the optional commercial control plane for subscription, entitlements and tenant provisioning. AxonForge retains its own application authorization and PostgreSQL data. A standalone deployment runs the same application locally, without CorePlatform or Simvora.

A customer-site Linux/Unix gateway runs the Rust edge agent with a dedicated account. The agent originates an authenticated HTTPS connection to the configured AxonForge server. A one-time enrollment code authorizes a specific gateway/site/workspace. The service persists a purpose-bound revocable credential locally with restricted permissions and verifies deployment-pinned signed configuration. No gateway credential or equipment address is delivered to the browser. There is no default inbound Internet access to the customer's equipment.

A native Rust Windows/Linux [desktop companion](desktop-agent.md) uses the same enrollment protocol and offline queue for approved simulator/fixture channels. Customers can operate the browser dashboard and the local app independently; the local app connects outbound to the authorized deployment and never reveals its device credential to the browser.

Approved equipment mapping is local to the gateway: protocol, local source reference, unit and minimum collection interval are associated with a specific site/asset/channel and approved revision. Simulator and physical measurements retain separate provenance. Telemetry is upload-only in the initial monitoring release.

## Operator-side hardware

| Input | Proposed boundary | Acceptance |
|---|---|---|
| Compatible USB/Bluetooth controller or joystick | Browser Gamepad API, virtual controller input only | Browser compatibility, mapping and disconnect tests; no physical authority |
| Custom ESP32 or other microcontroller remote | Device-specific local adapter and firmware | R22 isolated bench, identity and revision evidence |
| OEM industrial radio/joystick/pendant | Existing approved manufacturer interface | Equipment-specific R16–R20 engineering and commissioning |
| VR controller | Supported simulator/XR integration | Virtual-only input tests and explicit capability validation |

The browser can display live and stale observations, engineering records, simulation catalog or results and advisory events. Browser USB/Bluetooth gamepad sampling is implemented for virtual controller training only. A separate fixed synthetic authority/fault rehearsal generates SIL evidence without physical I/O. The existing browser application is a read-only monitoring and engineering UI, not a teleoperation or safety system.

Do not send generic actuator commands from JavaScript or the application API. A future approved physical control lane must be separately established per equipment, with local control authority, equipment-specific and revision-specific approvals, trained operators, independent protective functions, separate site authorization and loss-of-communication handling. Neither the cloud application, browser, general-purpose edge communications nor email is a safety controller. No physical command capability is added by the offline telemetry work.

## Software acceptance and live deployment

Use independent protocol fixtures, local TLS endpoints and disposable PostgreSQL for software regression. Test outages, process restarts, duplicate receipts, stale/invalid observations, enrollment expiry, revoked credentials and workspace boundaries. Simvora provides optional virtual engineering and training integrations; do not duplicate its numerical engines or claim support for unpublished provider APIs. Real equipment and live provider acceptance remain separate from software fixture acceptance.

For design reference: [NIST SP 800-82 Rev. 3, Guide to OT Security](https://csrc.nist.gov/pubs/sp/800/82/r3/final) and [MDN Gamepad API](https://developer.mozilla.org/en-US/docs/Web/API/Gamepad_API).
