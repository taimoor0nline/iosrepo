# R05 organization and workspace delivery

Local accounts, roles and audit principals belong to one workspace. Operators can provision scopes on the host or enable the [organization directory and workspace switcher](organization-access.md). Signing into another workspace requires an account there. Team membership alone grants no permissions.

Workspace catalog: customers, sites, asset locations, teams, team memberships, service partners, permanently classified partner accounts and explicit partner site grants. Membership is organizational metadata; role assignment remains in the existing role/user administration. Partner accounts must have their effective rights clamped to registry reading and site grants scoped before counting/pagination. Removing the last grant gives an empty asset view, not broad workspace access.

The CorePlatform repository source revision used for contract review is c3ea944ae352f7ad3063e4da8bdb7e899ff75397. Its `api/v1/service-identity/introspect` POST accepts an `X-API-Key`. CorePlatform wraps the introspection record in its standard API response. AxonForge requires `success=true`, no error and a `data` object with a verified identity. It rejects bare identity records and unsuccessful responses. This endpoint authenticates service keys. The implemented AxonForge adapter uses an explicit tenant/key-to-local service-account binding, requires scoped registry permission, verifies live every request and fails closed on outages. No private source is copied. Human federation, entitlement synchronization and live external deployment require their own supported integration contract and verification.

Use the existing shared table, audit filter and CRUD dialog controls. No physical operation is enabled.

## Standalone deployment

Run the current database migration before invoking maintenance commands. After the initial
`--bootstrap-identity` installation, a deployment operator can provision a new workspace
with `dotnet Robotics.Api.dll --provision-workspace`, supplying the following environment
values through the deployment's protected configuration:

| Variable | Value |
|---|---|
| `AXONFORGE_BOOTSTRAP_ORG` | Organization UUID (existing or new) |
| `AXONFORGE_BOOTSTRAP_WORKSPACE` | New workspace UUID |
| `AXONFORGE_ORGANIZATION_NAME` | Organization display name |
| `AXONFORGE_WORKSPACE_NAME` | Workspace display name |
| `AXONFORGE_BOOTSTRAP_USERNAME` | Unique initial administrator login |
| `AXONFORGE_BOOTSTRAP_DISPLAY_NAME` | Administrator display name |
| `AXONFORGE_BOOTSTRAP_PASSWORD` | Strong initial password supplied securely |

Remove bootstrap credentials from the running application's environment after provisioning.
A previously provisioned organization retains its existing name. Migrated organizations
and workspaces receive generated labels; administrators can rename their current workspace.
See [local account linking](organization-access.md#int-27-switch-workspaces) and
[federated session exchange](r05-federated-session-exchange.md) for other login paths.

Use the Workspace administration area to manage customers, sites, site location definitions,
teams, memberships, service partners and partner grants. Catalog changes use optimistic
versions and audit records; cross-workspace relational references are rejected. A partner
account is a permanently restricted account: it has read-only asset access to explicitly
granted sites, no directory access, and no asset access once all grants are removed.
See [asset location assignment](r05-asset-location-assignment.md) for site location controls.

## Optional CorePlatform integration

Standalone operation requires no CorePlatform settings. For an integrated deployment,
configure the actual trusted HTTPS origin and one explicit mapping per external tenant:
```dotenv
CorePlatform__Enabled=true
CorePlatform__BaseUrl=https://coreplatform.example.invalid
CorePlatform__Mappings__0__TenantPublicId=tenant-public-id
CorePlatform__Mappings__0__OrganizationId=<organization-uuid>
CorePlatform__Mappings__0__WorkspaceId=<workspace-uuid>
```
The origin above is only a placeholder. Duplicate external tenants or local workspace
mappings are refused. The administrator assigns an existing local active service
account with registry-read permission to the verified external tenant/key public IDs
using CorePlatform bindings. The external caller supplies its key from secret storage
as an `Authorization: CorePlatform <secret>` request header on GET asset endpoints.
Do not put the external secret in the UI, configuration mappings or repository.
The adapter introspects it on each request, requires both
`service_identity.introspect` and `axonforge.registry.read` scopes, honors expiry and
local binding revocation, rejects redirects, and fails closed. It does not issue
AxonForge sessions or broaden access to other endpoints.

On 21 December 2026 the CorePlatform API was started on loopback with a temporary
tenant, a scoped registry key and its own PostgreSQL database. Before binding the
key, registry access returned HTTP 401. With the service binding, reading assets
returned HTTP 200. The same key could not read identity users or post to the
kinematics endpoint. Removing the binding immediately restored HTTP 401.
Customer credentials, external deployment and human SSO still require separate
acceptance.

## Verification

- Five new PostgreSQL-backed R05 tests cover catalog CRUD, reference isolation,
  partner site restrictions, multi-organization/workspace provisioning, and a real
  HTTP introspection fixture with denial/revocation cases.
- The migration regression seeds the old R03 schema and credentials directly, then
  confirms preserved administrator access and audit history plus generated catalog data.
- Two production-build Chromium scenarios cover connected R04/R05 workflows, including
  UI access checks, team CRUD, audit fields and R04 responsive navigation at 360, 768,
  1024 and 1440 pixels.
- Frontend build, ESLint, TypeScript and three frontend unit tests pass.
- Final full backend regression: 69/69 passed against disposable PostgreSQL (no skips).
- SMTP regression: actual API and durable queue delivered both test and password recovery messages to a disposable STARTTLS fixture; delivery status committed and recovery token consumed once. No external SMTP provider or production credentials used.
- GitHub CI subsequently passed and [PR #9](https://github.com/taimoor0nline/iosrepo/pull/9) merged into main as `75f880a75e23acafad73ea9f82119f446fb2c154`. Live external provider validation remains pending.

## INT-29 restricted accounts and site access

In **Restricted accounts**, choose a service partner or internal staff member.
This permanently limits an existing human account to asset reads. The account
must also have `registry.read` through its roles. The account starts with no
visible assets. Classifying it invalidates workspace links and limits existing
sessions, including sessions with supplemental administrator roles. Disable
or retire a restricted account in **Users** when access ends.

Use **Site and asset grants** to add one grant per account and site. New grants
in the UI default to selected assets. Select at most 256 assets per grant, or
explicitly allow every current and future asset at that site. Saving an empty
selection hides all its assets. Deleting a grant revokes access to that site.
Other site grants continue to apply. Asset list counts, filters, pagination
and direct detail requests share the same restrictions. Equipment profiles,
OEM data, observations, integrations and registry changes remain unavailable.

The existing workspace API paths remain available under `/api/v1/workspace`.
For a staff member, post `accountId` and `internalAccount: true` to
`partner-accounts` without a service partner. For a partner, supply `accountId`
and the partner's `parentId`. Both account types use the existing `isPartner`
session flag for the read-only restriction.

| Request | Behavior |
| --- | --- |
| `GET site-assets?siteId=…` | Search and page the site's asset choices. Requires both identity management and registry read permission. |
| `POST partner-sites` | Send the restricted account record as `parentId`, the `siteId`, and `restrictAssets: true` with `assetIds`. Legacy requests omitting both asset fields retain whole-site access. |
| `PUT partner-sites/{id}` | Send the unchanged parent and site, the current `version` and an explicit mode. Use `restrictAssets: false` without an asset list to restore whole-site access. |
| `DELETE partner-sites/{id}?version=…` | Revoke this grant. The account remains restricted. |

Apply migration `20261222000400_ScopedAssetAccess` before using these controls.
Do not serve older API builds alongside restricted grants. Older readers only
understand whole sites. The database downgrade refuses to discard active
asset restrictions or internal staff classifications.
