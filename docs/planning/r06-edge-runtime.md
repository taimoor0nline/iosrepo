# R06 — Read-only gateway lifecycle

## Product boundary

The R06 candidate extends the existing edge inventory and site directory with
one-time enrollment, separate device authentication, a signed configuration
contract and gateway readiness heartbeats. It never connects to industrial
equipment or sends a machine command. R07 owns selected read-only protocol
connectors; R08 owns durable measurement buffering, retention, historical
observations and replay. R14 owns hardened deployment, software inventory and
signing-key rotation. No billing, simulation or controller is duplicated.

## Server setup

The feature is disabled by default. Supply a deployment-managed ECDSA P-256
private key in a protected PEM file (restrict access to the API service account).
The API rejects missing, public-only, malformed and wrong-curve signing keys
when enabled. Do not commit production keys, certificates, credentials or
runtime state to the repository.

For a laboratory-only key pair, use OpenSSL:

```sh
umask 077
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out edge-signing-private.pem
openssl pkey -in edge-signing-private.pem -pubout -out edge-signing-public.pem
```

Configure the API with `Edge__Enabled=true` and
`Edge__SigningKeyPath=/secure/path/edge-signing-private.pem`. Run the current
PostgreSQL migrations. Serve the API behind a correctly configured trusted
HTTPS ingress, with access limited to approved gateway-management hosts.
The Rust client refuses non-HTTPS origins and redirects and verifies the TLS
certificate using bundled public Web PKI trust roots or an explicitly supplied site CA.
Production ingress and network segmentation are deployment responsibilities.

A human administrator with `identity.manage` creates a gateway in the shared
Gateways grid for an existing authorized site. Issue its enrollment code once,
transfer it securely to the selected gateway, and never put it in source,
email, shell history, or tickets. Codes expire after 10 minutes. Rotate or revoke
using the versioned row actions. Existing inventory rows without credentials
are unprovisioned and may receive their initial enrollment code. The service
keeps only SHA-256 digests of random 256-bit codes/tokens. Browser/service/partner
credentials cannot exercise the edge device routes; device credentials cannot
exercise the business APIs.

## Gateway runtime (Linux/Unix candidate)

```sh
cargo build --manifest-path native/Cargo.toml --bin edge-agent
```

Provision the following settings using the site's protected runtime configuration:

| Environment variable | Purpose |
|---|---|
| AXONFORGE_EDGE_ORIGIN | Trusted HTTPS API origin (used only at enrollment; saved into local state) |
| AXONFORGE_EDGE_STATE_DIR | Private directory writable only by the gateway service account (0700) |
| AXONFORGE_EDGE_SIGNING_PUBLIC_KEY | Path to the trusted deployment-pinned P-256 public PEM |
| AXONFORGE_EDGE_CA | Optional path to a trusted site CA certificate |

Run `edge-agent enroll` and pipe the enrollment code from a protected secret
source into stdin; do not pass it on the command line or echo it. The gateway
stores its purpose-bound token in a private 0600 local state file, not encrypted
or TPM-bound; deployment must protect the service account, filesystem and
physical device. The agent acquires an exclusive process lock, persists state
atomically and refuses to replace a live enrollment. After confirmed revocation
it can be enrolled with a newly issued code. Loss of state requires credential
revocation and authorized re-enrollment rather than replay or sequence reset.

`edge-agent once` performs one management-plane cycle; `edge-agent run` repeats
at the 30-second schema-1 interval. An HTTPS configuration response carries exact
base64 JSON payload bytes and an ECDSA P-256 SHA-256 IEEE P1363 signature.
The client verifies the provisioned public key, all organization/workspace/site/
device identity fields, credential generation, read-only mode, schema, expiry,
and issuance high-water mark. Configuration leases last no more than 24 hours.
An offline network response retains a still-valid, verified local lease and
reports offline. Missing/expired/invalid configuration fails closed; an
authorization rejection clears the credential and configuration, persists the
revoked state and stops continuous polling. Revocation cannot be observed when
the device is disconnected. Local cached configuration is not permission to
operate equipment.

Heartbeats include a monotonically increasing persisted sequence, UTC device
sample time, quality and gateway readiness status. The server records receipt
time separately, rejects replay or implausible sample times and calculates
online/offline from server receipt time (90 seconds). Heartbeats do not edit
business-row audit timestamps or optimistic versions; reissue, rename, revoke
and enrollment produce security events. The runtime heartbeat reports only
gateway readiness, not machine measurement data. Durable telemetry buffering,
approved mappings, physical measurements and firmware are other batches.

## Contract and verification

See the [OpenAPI](../api/registry-contract.openapi.json). On a host with Rust stable, .NET 10 and a fresh disposable PostgreSQL database, run `cargo test --manifest-path native/Cargo.toml`, `cargo build --manifest-path native/Cargo.toml --bin edge-agent`, build the .NET API, and run `python3 tests/edge/roundtrip.py` with that fixture database configured. The dedicated GitHub edge CI job runs this round trip. The same-origin browser
BFF only allows the administration endpoints, not device endpoints. The device
routes use HTTPS and separate header schemes:

- POST /api/v1/edge/enroll — EdgeEnrollment (single-use secret)
- GET /api/v1/edge/configuration — Edge (device token)
- POST /api/v1/edge/heartbeat — Edge (device token)

Tests were written before implementation: three backend tests initially failed
on missing routes, and the Chromium scenario failed on missing Gateways
navigation. Final local regression: 73/73 PostgreSQL-backed backend tests (including four R06 scenarios and the upgraded legacy gateway migration), 3/3 production-build Chromium scenarios, 4/4 frontend unit tests, ESLint, TypeScript and production web build passed. The real API SMTP STARTTLS fixture delivered both test and password-recovery email, committed delivery status and consumed the recovery token once. The local NuGet cache resolved two Microsoft.Extensions transitive minimum-version dependencies at 10.0.16 instead of unavailable 10.0.0; GitHub CI will independently restore and verify the repository. Rust signature-verification tests and a real HTTPS Rust/.NET/PostgreSQL
enrollment, heartbeat, offline/reconnect and revocation fixture are included locally
for CI. The local environment has no Rust toolchain, and the permitted network
cannot retrieve it. Therefore neither Rust compilation nor the cross-language
fixture has been run here. GitHub publication and CI are pending explicit
authorization for R06. No hardware, physical network or field readiness is
claimed.
