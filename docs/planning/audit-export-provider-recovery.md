# INT-39 — Signed audit export and provider recovery review

The existing append-only identity and registry audit histories remain the
source. The export never includes credentials, provider requests, raw
observations, session tokens, or user names. Only an authenticated human
workspace administrator with `identity.manage` can request it; service and
partner identities are denied. The organization and workspace are derived
from the verified session and cannot be supplied by the client.

## Configure signing

Provision a dedicated NIST P-256 ECDSA private PEM key as a protected regular
file. The API accepts an absolute path in `AuditExport__SigningKeyFile`.
Keep both the file and parent directory under the service account's control
and never store the private key in source, browser, environment-variable
content or a public endpoint. On Unix the file must have mode 0400 or 0600;
on Windows enforce the equivalent private ACL. Symlink paths are not accepted.
The key is loaded for each export so operators can rotate it; keep historical
public keys and fingerprints independently archived. Leave the setting unset
to disable export. A configured but unreadable or invalid key yields HTTP 503.

The independent reviewer must obtain the corresponding public key and trust
its provenance **separately** from the export. For example, a deployment
operator can generate a key and public key on a secure host:

```sh
umask 077
openssl ecparam -name prime256v1 -genkey -noout -out /secret/audit-private.pem
openssl pkey -in /secret/audit-private.pem -pubout -out /safe/audit-public.pem
```

Archive the trusted public key under independent custody, with recorded
fingerprint and validity/rotation information. Use a different key for a
different deployment.

## Export and verify

POST `/api/v1/workspace/audit-export` with two UTC dates:

```json
{"from":"2026-12-01","to":"2026-12-22"}
```

The inclusive range is limited to 31 days and may end no later than the
current UTC date. Both histories are selected under one repeatable-read
snapshot, sorted by event UTC timestamp, source and ID. More than 1,000 rows
rejects the whole request (HTTP 409); narrow the range rather than silently
discarding records. The current day is necessarily a partial snapshot.
Unscoped identity events (including anonymous security activity) are not
included. A successful export is recorded as an append-only `audit.export`
identity event with the same export ID and actor; the event is not included in
its own payload.

The response envelope contains schema version, algorithm, key ID, Base64
payload and Base64 signature. The algorithm is ECDSA P-256 with SHA-256 and
DER-encoded ECDSA signature, over the exact UTF-8 JSON payload bytes (not
re-serialized JSON). The key ID is lowercase SHA-256 of the DER public
SubjectPublicKeyInfo. It is a selector/fingerprint, not itself a trust root.
The signed payload identifies the export, scope, actor, export time, dates
and immutable event IDs/actions/correlation IDs.

An independent verifier with Python 3 and OpenSSL can validate the exact
export and expected scope:

```sh
python3 tools/qa/verify_audit_export.py --envelope exported-audit.json \
  --public-key /safe/audit-public.pem \
  --organization YOUR_ORGANIZATION_UUID --workspace YOUR_WORKSPACE_UUID
```

The verifier checks the pinned public key fingerprint, signature, expected
scope and bounded schema, and returns nonzero on mismatch or malformed
input. A valid signature establishes authenticity relative to the
independently trusted key and integrity of the exported snapshot. It does
not establish completeness against omitted/deleted source records, protect
against a compromised signing key/service, or substitute for externally
archived checkpoints and independent security review.

## Provider recovery

GET `/api/v1/workspace/provider-recovery` is administrator-only and uses the
existing scoped CorePlatform entitlement and Simvora capabilities adapters.
It checks current provider status, not merely configuration, and reports
disabled, unmapped, not entitled, throttled or unavailable explicitly.
Queries have bounded timeouts; unavailable local receipt status has null
counts, not a fabricated zero.

The usage panel combines existing measured receipt counts (pending,
accepted, expired, destination/metric conflict) with the last local
attempt/acceptance timestamps. An unaccepted eligible receipt last tried at
least 60 seconds earlier is a retry-pending indicator, not proof that a
provider refused a request. A later accepted receipt clears this alert
through its actual stored evidence. Manual retry remains in the existing
usage-delivery workflow. TLS and the provider's actual financial ledger
remain independent validation dependencies.

Retention review reports last scoped scheduled run and policies overdue
by more than five minutes, excluding disabled schedules and evidence holds.
It never modifies retention policy, delivery claims, or device state.
The global scheduling row, lease credential and other workspaces' provider
or retention information are not exposed. The page is on-demand monitoring;
automatic paging/notifications and external archive custody remain
deployment responsibilities.
