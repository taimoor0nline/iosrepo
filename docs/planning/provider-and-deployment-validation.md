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
