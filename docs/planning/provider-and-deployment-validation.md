# Provider and deployment validation

21 December 2026 · Follow-up to the [25-batch simulator run](int01-int25-simulator-validation.md)

## Integration results

| Area | What ran locally | Acceptance still needed |
| --- | --- | --- |
| CorePlatform | Production-mode provider API and AxonForge used separate PostgreSQL databases. The uppercase product code passed directory, lifecycle and entitlement calls. The prior lowercase header returned 401. One synthetic usage event moved from missing to matched. Replay was idempotent, changed payloads were rejected and a different tenant was denied. | Authorized tenant, external identity provider, deployed credentials and invoice reconciliation |
| Service accounts | A scoped key granted access to assets only while its local binding was active. Protected administration and command routes remained inaccessible. | Site-approved service credentials and rotation |
| Simvora Studio | A reduced HTTPS host ran the actual catalog, access, launch and release handlers with a temporary identity issuer and generated output. Ticket replay returned 403. Unknown, accepted, duplicate and revoked imports returned 404, 201, 409 and 404. The original failure and file bytes survived revocation. | Full deployed Studio host, real engine run, external identity and user linkage |
| OEM mapping | The [CSV converter](oem-local-check.md) and Playwright imported a synthetic sheet. The draft preserved Arabic, arbitrary protocol settings, a high-precision decimal, a boolean and a Modbus register. The active revision stayed unchanged. | Manufacturer mapping, site and model review, independent approval and physical validation |
| Vision | [Frame-level scoring](vision-accuracy.md) checked pass, fail and blocked outcomes, missing frames, duplicate IDs, scope and exact thresholds. Browser inspection verified draft import and original file download. | Independently reviewed held-out labels and predictions from the selected model. No field accuracy estimate was produced. |
| Docker | An isolated Linux VM ran both Compose profiles. PostgreSQL was healthy, migration exited successfully, application health and login checks passed and anonymous access returned 401. Only the API received the read-only integration mount. | Complete multi-stage image builds on target hosts, external connectivity, scale and failover |

The Docker exercise used a published API and prebuilt web and Rust application outputs on runtime image layers. The isolated Compose configuration check used disposable files. Provider traffic was exercised separately. Run `docker compose -f deploy/compose.yaml build` before startup so the migration uses the same locally built image as the API.

## Running the regressions

Use a fresh disposable database in every browser run. Set `ConnectionStrings__Registry` to the application role. To exercise restricted grants, migrate as the owner first and apply `deploy/runtime-grants.sql` as described in the [recovery guide](int25-release-recovery.md). Set `AXONFORGE_TEST_MIGRATION_DB` to the disposable owner connection for the migration step only. The browser script clears it before starting the application. The OEM browser test requires Python 3 on Linux.

From the web directory, run `npm run test:browser` after building the API and web application. The CorePlatform and Studio browser specifications use independent, loopback-only fixtures. They require no vendor credentials. The additional runs against actual provider code described above used separate private checkouts and disposable identities. Run `node scripts/sso-browser-fixture.mjs` for cross-site sign-in.

Run `python3 -m unittest discover -s tools/integration`, `python3 -m unittest discover -s tools/qa` and `python3 -m unittest discover -s tests/deploy` from the repository root. Docker Compose must be available for the image configuration regression. The [staging checks](qa01-qa05-acceptance.md) support a read-only receipt comparison and an explicit check of advertised Studio capabilities.

## Docker and browser regression · 22 December 2026

Run the Compose check from the repository root on a disposable Linux CI runner with Docker Compose v2, Node.js 24, Python 3, curl and OpenSSL. Reserve loopback ports 3000, 3443 and 5080. The harness creates two synthetic organizations, exercises recovery and deletes the fixture volumes on exit. Use an isolated Docker daemon because the build writes the local application image tags.

```bash
(cd web && npm ci && npx playwright install chromium)
export AXONFORGE_BROWSER_EVIDENCE_DIR="$(mktemp -d)"
AXONFORGE_COMPOSE_BROWSER=1 bash tests/deploy/compose-smoke.sh
```

The opt-in browser run pins a temporary loopback certificate in Chromium and keeps the production cookie policy. It checks organization boundaries, denied host administration, site and asset creation, fleet pagination, roles, invitations and server-side session revocation. Each private evidence folder contains full-page PNG files and a URL manifest after a successful run. A latency failure still fails the smoke check even if browser checks pass.

For the separate browser suites, build the packaged web server in `web` with `AXONFORGE_STANDALONE=1 npm run build`. Copy the static tree with `mkdir -p .next/standalone/.next/static && cp -a .next/static/. .next/standalone/.next/static/`. Set `AXONFORGE_TEST_STANDALONE_DIR="$PWD/.next/standalone"` in the environment for `npm run test:browser` and `node scripts/sso-browser-fixture.mjs`. Use the disposable database and API prerequisites above.

### Local results

The first Docker run exceeded the 1,500 ms p95 limit for fleet reads in the 120-asset organization (2,096.79 ms). The default list repeated the telemetry joins in two count queries. A PostgreSQL regression now checks that only the page query references observation channels. The optimized path uses the existing scoped asset filters and stable pagination for code and name sorting. Site search, telemetry status and derived sorts still use the full projection.

On the rebuilt Docker image, fleet p95 in the larger organization was 1,428.30 ms and overall p95 was 1,066.37 ms. All 12 operation and organization combinations met the unchanged limits. The 480 requests at 12 workers had zero unexpected responses. The HTTPS browser run verified two isolated sessions and the rejection of both revoked cookies. Separate checks passed for 23 browser scenarios, cross-site SSO with a local provider, 181 .NET tests, 44 web tests, 18 Rust tests and 108 Python tests.

The offline Linux VM used Docker Engine 26.1.5 and Compose 2.26.1. Release binaries and the standalone web tree were built outside the VM. Docker built the runtime images inside it, with the engine's Debian OpenSSL package installed offline. Browser and load clients ran through loopback forwarding. Password authentication worked with the restricted PostgreSQL login. The API image logged a missing GSSAPI library, so Kerberos deployments require separate verification. A clean multi-stage build, representative infrastructure load, live providers and physical validation remain open.
