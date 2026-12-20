# R04 shared web UI and standalone email

## Run locally

1. Apply migrations and bootstrap a local administrator using the previous [identity setup](../api/local-identity.md). The new fifth migration adds verified recipient metadata and an email outbox.
2. Start the .NET API on loopback port 5080. The web client is the separate Next.js application in `web/`:

   ```sh
   cd web
   npm ci
   npm run dev
   ```

3. Open the address printed by Next.js. The web BFF forwards an allowlisted set of application paths, uses an HttpOnly/SameSite Strict session cookie and requires an exact browser Origin on mutations. Only deploy with HTTPS and set `AXONFORGE_WEB_ORIGIN` to the trusted public origin and `AXONFORGE_API_URL` to the internal API. The insecure local-cookie setting is restricted to loopback tests; never set it in production. Do not expose the backend on an untrusted network. Browser local timezone is used for audit dates, with independent calendar ranges and exclusive next-day UTC bounds.

## SMTP delivery

Disabled by default. Configure only in a protected server environment:

| Setting | Meaning |
|---|---|
| Email__Enabled | true to enable worker |
| Email__Host | Authorized SMTP relay hostname |
| Email__Port | Relay STARTTLS port (default 587) |
| Email__Sender | Single permitted sender address |
| Email__Username / Email__Password | Optional relay credentials, both or neither |
| Email__EncryptionKey | Base64 encoding of a randomly generated 32-byte secret; keep the same value across API instances/restarts |

The sender and enabled state appear in the Email page; SMTP host and credentials are deployment-managed, not editable by the browser. This avoids arbitrary relay connections, leaking secrets and turning the application into an open relay. Use a relay that supports authenticated STARTTLS or trusted relay access; implicit TLS port 465 and OAuth-provider adapters are not implemented. A certificate validation failure or lack of STARTTLS fails delivery rather than downgrading transport.

An authorized administrator independently verifies a human user's address and records the attestation through Users → More → Verified email. Clearing or changing the verified recipient invalidates outstanding recovery tokens. Sign in as a verified administrator to queue a test email to your own address. For assisted recovery use Users → More → Email recovery token for another enabled human; the token and outbox message are committed atomically. The recipient is rechecked before transmission, and superseded, expired and invalidated recovery messages cannot be sent. Manual assisted recovery remains available.

The PostgreSQL queue claims due rows with row locks, supports competing workers, encrypts message content using authenticated AES-GCM with per-message nonce and clears the payload on terminal status. Up to five send attempts with bounded exponential delay; test messages expire in one hour and recovery in fifteen minutes. SMTP acceptance is recorded as sent, not proof of inbox reception; SMTP cannot guarantee exactly-once delivery after a database/process failure. Recovery tokens are single-use and retain the existing password-reset rules. Protect the encryption key, backups and database; drain or expire outstanding queues before rotating the key. A delivery event and safe history exclude message content and credentials. SMTP is not a machine safety channel.

## Verification commands

```sh
cd web
npm run lint
npm run typecheck
npm test
npm run build
npx playwright install chromium
# The browser script requires a fresh disposable PostgreSQL database and compiled .NET Debug API.
ConnectionStrings__Registry='Host=localhost;Database=disposable;Username=postgres;Password=fixture' npm run test:browser
```

R04 originally supported R03's single standalone workspace; R05 extends provisioning and workspace-scoped administration. See the [R05 setup](r05-workspaces.md). No hardware operation is enabled. Real SMTP provider delivery and deployment acceptance require infrastructure supplied by the deployment operator.

## Package provenance

Runtime dependencies are installed from the npm registry and resolved by the checked-in lockfile. Next.js 16.5.1, React/React DOM 19.3.1 and Tailwind 4.3.5 declare MIT licenses; Lucide React 0.468.0 declares ISC. The development toolchain includes TypeScript and Playwright (Apache-2.0), ESLint and Prettier (MIT), and MIT-licensed type definitions. SMTP uses the .NET runtime transport; no third-party mail client or vendor code was copied. Transitive package licenses and notices remain in their distributed packages; the final release inventory and license review remain R14/R15 tasks.

The test suite includes the disposable PostgreSQL and TLS SMTP integration tests. `tests/smtp/roundtrip.py` generates a fresh local certificate and trusts it only in its test API process; it uses `example.invalid` fixture addresses and never sends messages to a real mailbox. The CI workflow executes it after the backend tests against the empty disposable service database.

## Local verification (20 December 2026)

- Exact-package .NET restore succeeded; the complete .NET suite passed **64/64** against a disposable PostgreSQL instance, including generated OpenAPI, scoped identity and email access, retry behavior, migration coverage, and transport security.
- The actual API and PostgreSQL outbox delivered both test and recovery messages to an isolated STARTTLS relay fixture; the recovery token reset the password once, and replay was refused.
- The web production build, TypeScript, ESLint, and three frontend unit tests passed; the production npm dependency audit reported zero known vulnerabilities at the time of testing.
- The Chromium/Playwright browser suite passed **1/1** connected end-to-end scenario (17.6 seconds) against the production web build, real API and isolated PostgreSQL. The scenario includes login/logout, role/user create and edit, audit and combined date/user filters, server-side paging/sorting, modal focus and keyboard dismissal, verified email, issue/rotate/disable service credentials, email settings/history, four widths (360/768/1024/1440), deletion, CSRF rejection, role-restricted navigation/API and session revocation. Earlier runs exposed accessible-selector and row-menu viewport issues, which were corrected before the final pass. Browser diagnostics remain local and use disposable fixture credentials. This is targeted regression evidence, not a complete WCAG conformance audit.
- Production mail provider credentials, external mailbox delivery, deployment environment acceptance, and the remote PR/CI workflow have not been verified by these local tests. No equipment or physical operation was tested.

## Repository consolidation

[PR #8](https://github.com/taimoor0nline/iosrepo/pull/8) passed Rust, .NET and web GitHub CI and merged into main as `f15ede5653d1d2dbc1a6a873017d88cf115d7381`. Production SMTP provider validation remains separate.
