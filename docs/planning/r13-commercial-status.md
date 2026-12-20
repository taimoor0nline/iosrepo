# R13: CorePlatform commercial status

The optional, read-only adapter queries the product integration API using a tenant-bound product key kept in an absolute, deployment-mounted secret file. It reads tenant lifecycle and the explicitly configured feature entitlement. The server checks the returned tenant, product, feature, timestamps and expiry; unverified or unavailable responses never report an entitlement. No subscription or entitlement is written and no billing is duplicated.

Configure `Commercial__Enabled=true`, `Commercial__BaseUrl` (HTTPS origin), `Commercial__FeatureCode` (a registered AxonForge feature, not a guessed plan), and a mapping per tenant using `Commercial__Mappings__0__TenantId`, `OrganizationId`, `WorkspaceId` and `KeyFile` under the same prefix. Use a dedicated product key scoped to `product.tenant.read` and `product.entitlements.read`. Do not set keys in frontend variables, images, or committed files. The adapter is disabled by default. The HTTP loopback flag exists only for development fixtures.

Administrators can refresh the read-only subscription status on the workspace page. `GET /api/v1/workspace/commercial-status` returns state, feature code, subscription status, ceiling, verification timestamp and expiration (nullable where unavailable). Tenant identities and keys are not returned. This endpoint does not enforce commercial limits, issue identity sessions or submit usage/billing events.

Actual commercial release requires registering AxonForge features, provisioning tenant-specific keys and approved workspace mappings, defining usage metric/entitlement enforcement policy, and live contract acceptance. Human federation is a separate capability.
