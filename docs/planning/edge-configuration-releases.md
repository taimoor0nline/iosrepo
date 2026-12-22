# INT-41: controlled gateway configuration distribution

## Scope

An internal workspace administrator with `identity.manage` may issue an immutable, monotonic per-gateway read-only configuration release referencing a site approval. Partner and service identities are excluded. The gateway must have an active enrollment. This release selects an **offline authorization validity** of 1, 6 or 24 hours; the existing fixed 30-second runtime cadence, approved channel permissions, local connector ownership and read-only mode remain unchanged. This is not a general remote configuration editor, OTA software installer or proof of physical commissioning. Software binaries retain the separate operator-pinned artifact verification process and approved local deployment procedures.

The first managed release explicitly changes the gateway from legacy automatic lease issuance to governed release issuance. Before this transition, signed schema-1 configurations continue to work with existing gateways. Managed configurations add optional `releaseId` and `releaseSequence` fields to the signed bytes; older clients may consume the read-only lease but do not record a deployment acknowledgement. Use the updated runtime to obtain the acknowledgement.

The active credential and release issuance are serialized under the credential row lock. The latest release ID and gateway record version must match those reviewed by the administrator; stale requests cannot overwrite it or accidentally approve a different enrollment generation. Credential renewal/revocation ends the generation, invalidates device tokens, and prevents the new enrollment from obtaining a managed configuration until an administrator issues a replacement for that generation; a managed gateway never silently falls back. Reverting to an earlier lease duration requires a new approved sequence.

## Signed lease and deployment evidence

The existing authenticated outbound HTTPS configuration endpoint uses the deployment-pinned P-256 signing key and binds signed bytes to the organization, workspace, site, device and generation. A managed release produces a persisted signed delivery at the first request, and reuses that exact envelope until its remaining validity reaches five minutes. Then a new envelope under the same release is issued and requires a new acknowledgement. Previous deliveries, their payload hashes and their acknowledgements remain in the database and identity audit history. Issuance stores the exact base64 payload, signature, SHA-256 of the decoded signed bytes, server issuance/expiry and a monotonically increasing delivery ordinal. A client cannot acknowledge an unissued, expired, superseded, wrong-generation or differently hashed delivery. Equal retry for the same current delivery returns 204 without rewriting its first acknowledgement or audit event.

The current Rust runtime verifies the existing signature, signed scope, read-only mode, validity and approved lease length. The protected local state persists the greatest managed release sequence/ID and latest issuance time; it refuses older signed releases and legacy fallback for that enrollment. Only after successful durable local cache persistence does the runtime send the computed payload SHA-256 acknowledgement. Lost HTTP responses are retried idempotently. Acknowledgement means receipt and verified durable cache on the credential-bearing client; it is not remote attestation, proof that local connector or equipment operation is commissioned, or proof of possession of a particular software binary.

Offline operation remains bounded by the existing signed lease and approved channel lease; an offline gateway cannot learn a release replacement/revocation until it reconnects or its cached lease expires. Independent machine safety controls remain responsible for protective action.

## API

All paths are versioned under `/api/v1`.

| Method and path | Principal and behavior |
| --- | --- |
| GET /edge-releases | Human identity administrator; workspace-scoped paged records, search on gateway code/name and approval reference; common date/actor filters, sortable columns, status filter |
| GET /edge-releases/{releaseId} | Scoped immutable release metadata and latest delivery state; not raw credential or executable content |
| GET /edge-releases/gateway/{edgeId} | Scoped gateway record version and latest release; `release` is null when no managed history exists |
| POST /edge-releases | Human identity administrator; `{"edgeId":"uuid","expectedGatewayVersion":"uuid","previousReleaseId":null,"leaseHours":1,"approvalReference":"SITE-CHANGE-123"}`; later issuance requires exact prior release ID. Returns 201 and saved ID/version; invalid fields 400, unknown scope 404, stale/inactive 409. |
| GET /edge/configuration | Existing device-authenticated route; returns signed envelope `{"payload":"base64","signature":"base64"}`; 401 invalid token, 409 replacement needed after enrollment generation changes |
| POST /edge/configuration/acknowledgement | Device-only; `{"releaseId":"uuid","releaseSequence":1,"payloadSha256":"64 lowercase hex characters"}`; 204 exact current acknowledgement; 401 invalid credential, 400 malformed, 409 stale or wrong release/hash |

The admin page lists historical releases and current status (`pending`, `awaiting-acknowledgement`, `acknowledged`, `expired`, `superseded`, `generation-ended`). Audit creation/updated fields refer to immutable release issuance; delivery issuance and acknowledgement have their own timestamps and identity audit events. Signed and acknowledgement history is immutable, apart from a one-time transition from null to the first acknowledgement time. Apply the dedicated schema migration and runtime grants before deploying the API. The runtime role has no release UPDATE/DELETE, no delivery DELETE, and only acknowledgment-column UPDATE.

## Validation and remaining gates

Targeted .NET integration tests exercise signing, credential and workspace scope, approved duration, stale prior version, exact digest, idempotence, generation change, append-only history, and audit. Rust configuration tests exercise optional managed fields, bounded durations and cryptographic integrity; the real TLS round-trip fixture tests verified persistence, lost acknowledgement receipt, replacement and rejection of a replayed older signed configuration. The browser workflow uses the real API and a fixture device token, including pending and acknowledged status, exact digest details and responsive grid.

Production acceptance still requires site change-control approval and qualified operator review, signing-key custody and rotation, measured fleet load, outage drills and actual client deployment verification. Key rotation may require explicitly issuing another release to immediately replace a still-valid stored signed delivery; do not treat software acceptance as site/device commissioning.
