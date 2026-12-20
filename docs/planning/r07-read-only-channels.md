# R07 — approved read-only channel foundation

A human workspace administrator registers a draft channel associated with an
existing asset and gateway at the same site. The mapping is immutable; retire
it and register a new unique code for a changed mapping. Approval records an
external review reference and immutable revision; retiring preserves that evidence.
The gateway uses its existing purpose-bound Edge token, never browser sessions.
Only approved mappings assigned to that exact gateway are returned.
Site/workspace joins and database foreign keys enforce isolation. A transaction
shares the active credential lock to serialize against revocation. Maximum 200
non-retired channels per gateway; declared interval 1–3600 seconds.

Protocol values identify an externally reviewed read-only signal mapping for
OPC UA, Modbus TCP or MQTT. Source reference is an opaque local identifier,
not an address, URI, secret or method. No direct protocol drivers, register writes,
control, discovery, or physical readings have been implemented or certified.
Source kind is explicitly declared fixture or measured; measured status is not
independent evidence of a physical observation. Actual adapters still need a
selected proven library/approved gateway and independent protocol fixture tests.
Modbus RTU requires a chosen device profile.

The API lifecycle test was RED on missing routes and GREEN on PostgreSQL.
BFF allowlist unit test was RED and then GREEN; all five frontend unit tests
passed. TypeScript passed. Shared grid and full-page draft form are in this
candidate. Production web build and the channel navigation/full-page form Chromium scenario passed. Full regression is tracked separately.
No remote publication or hardware acceptance claimed.
