# Organization access

## Upgrade

1. Back up the database. Drain older API instances before allowing new assignments. Older readers cannot enforce selected-asset grants or the new session rules.
2. Apply the four migrations in order with the schema owner using `dotnet Robotics.Api.dll --migrate`. They add workspace links, supplemental roles, asset selections and invitations.
3. Apply [runtime grants](../../deploy/runtime-grants.sql) as the owner. Run the [permission check](../../tests/deploy/runtime-permissions.sql) against a disposable migrated database. Start the matching API and web builds. The runtime login must remain separate from the owner.
4. Review access with two isolated workspaces. Check the administrator, a reader and a restricted account before inviting users. A rollback that predates these restrictions requires a compatible backup or removal of the new assignments under operator review.

Use API environment settings for the optional host privileges and seat limits. With Docker Compose, supply them under `services.api.environment` in an operator-controlled override. Do not expose them to the web container. Use the same settings on all API replicas and CLI provisioning hosts.

## INT-26 Manage organizations and workspaces

Platform administration defaults to disabled. A human operator needs a direct local login, `identity.manage`, and a deployment-level grant. Workspace roles, partner accounts, service tokens, federated sign-ins and linked-workspace sessions cannot confer this grant.

1. Run migrations and apply the updated runtime grants. On a trusted host, set the registry connection and `AXONFORGE_BOOTSTRAP_ORG`, `AXONFORGE_BOOTSTRAP_WORKSPACE` and `AXONFORGE_BOOTSTRAP_USERNAME` for the intended active account. Run the API maintenance command `--platform-admin-pin`. It prints `actor-id:credential-stamp` without changing access.
2. Configure the API process environment, replacing each placeholder. Increment the array index for each additional grant. Keep deployment settings under operator control.
   ```text
   PlatformAdministration__Administrators__0__OrganizationId=<organization UUID>
   PlatformAdministration__Administrators__0__WorkspaceId=<workspace UUID>
   PlatformAdministration__Administrators__0__ActorId=<actor UUID>
   PlatformAdministration__Administrators__0__CredentialStamp=<64 lowercase hex digits>
   ```
3. Restart the API, sign in directly, then open **Organizations**. Remove the grant and restart all replicas to withdraw access. Any password change or reset invalidates the stamp. Verify the operator's identity independently before generating and applying a replacement stamp.

Use **Create organization** to provision a first workspace and its local administrator atomically. **Add workspace** gives an existing organization a separate workspace and local administrator. Logins are globally unique. A new administrator has no platform grant. Renames require the current organization version. The directory supports search and workspace audit filters. Provisioning and rename events use the verified operator's source scope. The workspace's local audit metadata identifies its initial administrator.

Standalone installs assign new UUIDs. With Commercial or CorePlatform enabled, supply exact mapped IDs. Commercial directory verification and an active package entitlement are required. When CorePlatform federation is enabled, configure its matching workspace mapping too. Provider verification failures return HTTP 503 and create nothing. These operations create local records only. They do not create a CorePlatform tenant, make a billing change or issue credentials upstream.

The host command `--provision-workspace` enforces the same entitlement policy on integrated installations. The initial `--bootstrap-identity` command remains limited to an empty installation. See the [API contract](../api/registry-contract.openapi.json) for all request fields.

## INT-27 Switch workspaces

One person may have local accounts in different organizations. Each account has its own username, permissions, seats and audit history. From the workspace menu, choose **Link workspace** and verify the current password and destination credentials. Only the home login can manage links. Matching names or email addresses never link accounts.

Switching replaces the session token without extending its original expiry. The web gateway keeps the token in an HttpOnly cookie. The UI returns to the profile and notifies other open tabs. Save changes before switching. Signing in directly to the destination does not create a return path to the home workspace. Service, federated and site-restricted sessions cannot link or switch.

| Route under `/api/v1/identity/workspaces` | Behavior |
| --- | --- |
| `GET` | Return the current, home and available linked accounts. Treat every returned ID as opaque. |
| `POST /link` | Verify `currentPassword`, `username` and `password` under the login rate limit. |
| `POST /switch` | Supply a listed `id`. API clients must replace the old token with the newly issued session. |
| `DELETE /{id}` | Revoke a link from its home account. |

Disabling, deleting, restricting or rotating credentials for either account invalidates the link. Revoking either member of a paired session ends access through the pair.

## INT-28 Assign roles

In **Users**, choose one primary and up to 31 additional roles. Effective grants combine within that workspace only. A user update replaces the full assignment, so clients must send `additionalRoleIds` to preserve existing additional roles. Role changes can invalidate active sessions.

The migration gives existing identity managers explicit engineering, advisory and invitation grants. Review these assignments before delegating. `identity.manage` controls workspace security, including role assignment. For narrow delegation, grant only the relevant module permissions. See [permissions and user updates](../api/local-identity.md#multiple-roles-and-delegated-access).

## INT-29 Restrict site and equipment access

**Restricted accounts** classifies staff or partners permanently as read-only. In **Site and asset grants**, choose a whole site or up to 256 assets at that site. An empty selection denies every asset. Removing a grant never widens access. [Existing site grants and API fields](r05-workspaces.md#int-29-restricted-accounts-and-site-access) describe the migration and compatibility rules.

## INT-30 Invite users and manage seats

Grant `invitations.manage` to a human workspace member who may invite people. Delegates see and revoke only their own invitations. They can assign a single role whose permissions they hold, excluding `invitations.manage` and `identity.manage`. A manager who also holds `identity.manage` can manage all invitations in that workspace and assign roles up to their own effective grants. Partner and service accounts cannot manage invitations.

Open **Invitations**, choose a username, display name and permitted role, then privately deliver the username and one-time link to the verified recipient. AxonForge does not email the link or verify mailbox ownership. Treat the link as a credential. It expires in 48 hours. Revoke and reissue a lost or misdirected link. The recipient chooses a 15–128 character password and signs in separately. Acceptance creates a new account only. It rechecks the issuer’s eligibility, original role version and available seats. Changed or deleted roles require a new invitation.

The API base is `/api/v1/identity/invitations`. Use `GET` for the paged directory, `GET /options` for eligible roles and seat usage, `POST` with `username`, `displayName` and `roleId` to issue, and `POST /{id}/revoke` with `version` to cancel. Only issuance returns the raw token. The browser receives it in a URL fragment, and sends it with the password in the body of the rate-limited anonymous `POST /accept`. PostgreSQL retains only the token digest and clears it on acceptance or revocation. Issue, acceptance and revocation are audited.

### Seat configuration

Use identical settings on every API replica and provisioning host. Standalone installations have no cap until configured. Each enabled human account, including administrators and partners, consumes one seat in its own workspace. Additional roles, service accounts, disabled or deleted accounts and pending invitations consume none. Invitations do not reserve capacity. A workspace lock serializes user creation, re-enabling and invitation acceptance. A full plan returns HTTP 409. Lowering a cap leaves existing accounts enabled.

| Server setting | Effect |
| --- | --- |
| `Seats__DefaultLimit` | Optional positive integer applied to each workspace without an override. |
| `Seats__Mappings__0__OrganizationId`, `Seats__Mappings__0__WorkspaceId`, `Seats__Mappings__0__Limit` | Exact organization/workspace pair and a positive integer override. Increment the index for additional pairs. Duplicate pairs prevent startup. |
| `Seats__CorePlatformFeature` | Optional, dedicated CorePlatform seat feature approved for this product. Must differ from `Commercial__FeatureCode`. Enable `Commercial` and configure the tenant mapping and key for every managed workspace first. |

With the commercial seat feature configured, the lower of the local cap and verified CorePlatform ceiling applies. A zero ceiling blocks new seats. A missing tenant mapping, inactive entitlement, absent ceiling, expired response or unavailable provider blocks new grants with HTTP 503. Operators can still list and revoke invitations. Verify the approved feature code and tenant-specific ceiling against the live provider before enabling enforcement. Local integration tests use a loopback provider fixture.

## Software verification on 22 December 2026

The combined branch passed these checks using disposable fixtures.

| Check | Result |
| --- | --- |
| .NET tests with PostgreSQL 16 | 177 passed, none skipped. Includes switching races, role changes, seat contention, tenant isolation, credential recovery and provider simulations. |
| Production Next.js build | TypeScript, ESLint, build and 44 web tests passed. |
| Chromium | 23 Playwright tests passed across six cohorts. Separate cross-site SSO, strict cookie and invalid-state checks passed. |
| Runtime permissions | Fresh migrations, grants, SQL privilege checks, bootstrap and browser use under the restricted runtime login passed. |
| Python | 108 tests passed across QA, integration, deployment, desktop and embedded suites. Docker Compose rendered both deployment profiles. |
| API contract | The OpenAPI 3.1 document validated with all local references resolved. |

Run the database-backed suite with `AXONFORGE_TEST_POSTGRES` set to a disposable PostgreSQL instance. For browsers, build the API and web app, then use `npm run test:browser` from `web` with a disposable database, runtime connection, migration connection and Chromium. The harness creates a separate platform workspace with a three-seat limit. It never needs a real provider credential.

CorePlatform and Simvora traffic used local provider fixtures. Live tenant entitlements, billing reconciliation, built container images, production capacity and physical commissioning remain separate acceptance work.
