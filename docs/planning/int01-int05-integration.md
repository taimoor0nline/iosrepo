# Integration iteration 1 — SaaS, distribution and deployment

This iteration implements the AxonForge side of the next five batches. It does not change CorePlatform or claim a deployed commercial provider, live customer, OS-trusted installer, or physical equipment acceptance.

## INT-01 — Tenant onboarding and federation

A scoped administrator can verify the tenant directory snapshot via the existing product integration contract. The trusted response must match the configured tenant, provider, freshness, bounded subject list and revision. The UI reports counts rather than exposing names or addresses. Use tenant-scoped keys with product.identity.read, product.tenant.read and product.entitlements.read; --provision-commercial-workspace also requires a verified directory and active configured entitlement before invoking the existing controlled local provisioning process. Standalone provisioning is unchanged. Individual ordinary local accounts and immutable provider subject mappings still require administrator approval; directory entries are not blindly auto-provisioned or elevated.

The optional browser SSO path uses authorization code with S256 PKCE and short-lived HttpOnly state, a fixed public callback, server-side token exchange, real backend introspection and original local account restrictions. The application token never appears in the browser's JavaScript. A local-session cookie remains Strict; a same-site continuation page follows the provider callback. Register a public PKCE OAuth client with the same client ID, scope, audience and issuer expected by the existing API introspection configuration. The provider must support the existing introspection contract; CorePlatform's product directory is not assumed to be an OAuth authorization server. There is no automatic identity matching by email. Live SSO and multi-tenant product deployment registration remain acceptance gates.

Configure the web process with AXONFORGE_SSO_ENABLED=true, AXONFORGE_SSO_AUTHORIZE_URL, AXONFORGE_SSO_TOKEN_URL (same trusted HTTPS origin), AXONFORGE_SSO_CLIENT_ID, AXONFORGE_SSO_SCOPE and exact AXONFORGE_WEB_ORIGIN. Register /api/sso/callback at the provider. Configure the existing FederatedIdentity settings in the API. No client secret is passed to the browser; use a PKCE public client plus separate confidential introspection settings. Keep local sign-in available for emergency/admin accounts. Never use loopback fixture flags in production.

## INT-02 — Metering

Commercial__UsageDeliveryEnabled is opt-in (requires Commercial__Enabled), with explicitly registered lowercase axonforge.* UsageMetricCode, explicit UTC UsageStartUtc and per-workspace tenant key with product.usage.write. Each server-generated measured capture counts once as an event of quantity one. Fixture and pre-cutoff data are not sent. The admin workspace panel submits at most five eligible records per action; optionally set Commercial__ScheduledUsageDeliveryEnabled=true to deliver automatically, scanning one mapped workspace per 30-second cycle in round-robin order, with at most five receipts per cycle. The worker is disabled by default, shares the exact same transactional claims and provider idempotency keys as manual submission, and records distinct commercial.usage-auto-attempted/accepted audit events without inventing a human actor; the provider contract is nonfinancial usage evidence, not automatic billing. Destination and metric are frozen before first attempt; same receipt UUID is retried, provider response must match tenant/product/event, uncertain delivery stays pending, 30-second retry interval and explicit expired/mapping-conflict counts. The provider accepts only a seven-day reporting window, so the client allows a one-minute margin. Do not change the approved metric/cutoff/destination without reconciliation. Meter registration, actual plan and commercial reconciliation are live-provider gates.

## INT-03 and INT-05 — Provider and deployment configuration

The existing durable email service supports mounted password and AES encryption key files via Email__PasswordFile and Email__EncryptionKeyFile. Direct and file values may not both be configured. Production SMTP remains STARTTLS with certificate verification, scoped verified-recipient recovery and the existing durable outbox. Do not store provider credentials in the repo, Compose environment or frontend.

For standalone use deploy/compose.yaml. For integrated deployments add deploy/compose.integrated.yaml and set AXONFORGE_INTEGRATION_CONFIG_DIR to a private operator-managed directory accessible by the application container UID. Its config.json can include only Commercial, CorePlatform, FederatedIdentity, Email, Edge and Simvora configuration sections, and should reference private mounted files under /run/axonforge/integrations. Defaults remain disabled; explicit settings in config.json override the Compose base defaults. Only the API receives the read-only integration mount. Migrations use the registry connection alone. See [runtime database grants](int25-release-recovery.md) to separate the API login from migration credentials. Set the required public origin and secrets as in R14; optionally set the nonsecret web SSO settings above. Use the same runtime in on-premises and cloud configurations. Run disposable smoke tests before promotion. Real DNS/TLS, provider keys, infrastructure and production capacity/security acceptance remain deployment-specific.

## INT-04 — Desktop distribution

Both CI platforms produce a package ZIP alongside executables/checksums. The offline release tool in tools/desktop/release.py builds a fixed-file package, signs its manifest with a separate P-256 release key, verifies target, sequence, expiration, size and SHA-256 and installs into a managed per-user directory. Only use the installer/verifier distributed from a trusted channel and public key provisioned independently of the package. It requires Python 3 and OpenSSL; the current package format matches the existing signed artifact manifest. Do not distribute a fixture key as a trusted release key. Installation keeps prior version directories, atomically records the current version and rejects same/lower sequence. An authorized rollback is an explicitly signed higher-sequence package containing the approved prior build; stop the agent first and preserve its separate local state. It cannot launch, update automatically, or touch hardware. Managed root and key ACLs, OS Authenticode/package signing, production release signing key, interactive Windows install and update policy remain release acceptance gates.

The package must contain SHA256SUMS entries for both final executables. Use the
two-column format emitted by the platform build after applying any OS signatures.
The packager, signer and verifier compare both entries with the actual bytes.
Preserve the entire installation root across upgrades. A missing or stale
current.json alongside release directories requires operator review.

### Signing without exporting the release key

Prepare the exact payload on the release host. Supply an approved release sequence,
a UTC expiry and an independently reviewed package. For Windows, change the target
to `windows-x86_64` and use its corresponding archive.

```bash
python3 tools/desktop/release.py prepare --package desktop.zip --target linux-x86_64 \
  --version "$VERSION" --sequence "$SEQUENCE" --expires "$EXPIRES" --payload release.json
```

The authorized signing service signs the exact bytes of release.json using
ECDSA P-256 with SHA-256 and returns the binary DER signature in release.der.
Keep the release key with the signer. Verify the returned signature using
the independently provisioned public key before publishing the envelope.

```bash
python3 tools/desktop/release.py attach --package desktop.zip --target linux-x86_64 \
  --payload release.json --signature release.der --public-key "$PIN" --manifest signed.json
python3 tools/desktop/release.py verify --package desktop.zip --target linux-x86_64 \
  --manifest signed.json --public-key "$PIN" --minimum-sequence "$SEQUENCE"
```

This workflow verifies the application release envelope. Platform code signing,
certificate management and operating-system trust verification remain separate.

## Verification

CI exercises the CorePlatform contract fixture, existing real PostgreSQL/RFC 7662 backend tests, cross-site browser PKCE and strict-cookie fixture, STARTTLS encrypted outbox fixture via mounted secret, both desktop release builds, offline install/tamper/downgrade verification and actual Linux native launch from installed bytes, and standalone plus integrated Compose deployment and disposable backup/restore. See the exact PR CI result. No real provider or equipment has been configured.
