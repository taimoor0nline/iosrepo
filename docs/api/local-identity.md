# Standalone identity and administration

See [organization access](../planning/organization-access.md) for platform administration, account linking, site access and invitations.

A local human account has one primary role and up to 31 additional roles in its workspace. Service accounts have one role. The authenticated session supplies the organization, workspace and actor for every protected request. The [OpenAPI contract](registry-contract.openapi.json) lists the request and response fields. R05 adds explicitly provisioned, independent workspace accounts and local team memberships. The [R05 setup](../planning/r05-workspaces.md) documents the optional CorePlatform service-identity binding and partner site restrictions. An optional [API-only federated access-token exchange](../planning/r05-federated-session-exchange.md) is available for approved external subject mappings. Browser SSO and a live provider remain pending.

## Setup

1. Configure `ConnectionStrings__Registry` securely. Apply the [PostgreSQL migrations](../deployment/postgresql.md) with `dotnet run --project src/Robotics.Api -- --migrate`. On an existing installation, retain the original administrator.
2. For a fresh installation, use a protected deployment environment to set `AXONFORGE_BOOTSTRAP_ORG` and `AXONFORGE_BOOTSTRAP_WORKSPACE` to nonempty UUIDs. Supply `AXONFORGE_BOOTSTRAP_USERNAME`, `AXONFORGE_BOOTSTRAP_DISPLAY_NAME` and `AXONFORGE_BOOTSTRAP_PASSWORD` through secure configuration.
3. Run `dotnet run --project src/Robotics.Api -- --bootstrap-identity` once. Remove the bootstrap secrets immediately. This creates the workspace if needed and the initial administrator in one transaction. Subsequent bootstrap attempts fail.
4. Start the API with restricted database credentials. Use TLS outside local development. Keep maintenance commands private to authorized deployment operators.

Usernames are globally unique in the standalone installation. They are trimmed and lowercased, with 3–100 ASCII letters, digits or characters from `._-@`. Passwords must contain 15–128 characters. Salted passwords use PBKDF2-SHA512. The database stores only SHA-256 digests of opaque tokens. Keep passwords and raw tokens out of URLs, request logs, traces and persistent browser storage.

## Sessions and profile

All paths below are relative to `/api/v1/identity` unless specified otherwise. Send a token in the `Authorization: Bearer <token>` header. Each request checks expiry, revocation, account status and current grants.

| Operation | Behavior |
|---|---|
| `POST /login` | Submit username and password for an eight-hour session. Failed credentials return 401. |
| `GET /me` | Return verified identity, scope, service flag and permissions. |
| `GET /profile` and `PUT /me` | A human user reads their profile and updates only their display name using its current version. |
| `GET /sessions` | List the caller's active sessions with issue and expiry times and a current-session marker. Administrators can specify a human `userId`. |
| `DELETE /sessions/{id}` | Revoke a specific session owned by the caller or a user managed within the workspace. |
| `DELETE /users/{id}/sessions` | Administrators revoke all active sessions of a human user. |
| `POST /logout` | Revoke the current credential. |

Five consecutive login failures lock the account for 15 minutes across API processes sharing PostgreSQL. Login, change and reset also share a limit of 20 requests per minute per peer IP per process. Excess requests receive 429. A reverse proxy can make several callers share a peer address. Configure rate controls at the trusted ingress before rollout. The API ignores untrusted forwarded headers.

## Users, roles and services

Treat `identity.manage` as full workspace administration because its holders can assign any workspace grant. Read `GET /permissions` for supported grants and `GET /role-templates` for nine starting configurations. Templates are suggestions for creating roles. Even the administrator templates apply only to the current workspace. No permission enables equipment control.

- Use `GET /users`, `GET /roles`, `GET /services` or append `/{id}` to retrieve details. Lists support paging, sorting, search, creator and updater filters and independent creation and modification date ranges. Use ISO 8601 timestamps with offsets, inclusive starts and exclusive ends. Account lists accept status `enabled` or `disabled`. The default page size is 25 with choices 10, 25, 50 and 100.
- Create roles and users with `POST /roles` and `POST /users`. Use `PUT /roles/{id}` or `PUT /users/{id}` with the current UUID version. Set `enabled` explicitly when editing a user. Disabling or reassigning the user revokes their sessions. Changing the permission set of a role revokes existing credentials and clears outstanding recovery tokens for its members. Rotate affected service credentials before reuse.
- Supply the version in `?version={version}` for deletes. `DELETE /users/{id}` retires a user, clears credentials and retains actor history and the reserved username. `DELETE /roles/{id}` requires an unreferenced role. Stale changes, duplicate identifiers, incompatible assignments and removal of the final enabled human administrator return 409. Reload the record before resolving a conflict.
- Create a passwordless account with `POST /services` using a role restricted to `registry.read` and/or `kinematics.use`. Save its 30-day token directly to a secret store. `POST /services/{id}/rotate` requires the current version in the body and immediately revokes prior credentials. Only issuance and rotation return a raw service token. `DELETE /services/{id}?version={version}` disables the account and revokes its credentials. Human profile, password and session management are unavailable to services.

### Multiple roles and delegated access

Supply the primary `roleId` and a distinct list of other workspace role IDs in `additionalRoleIds` when creating or updating a human account. A user update replaces the entire assignment. Omitting the list assigns only the primary role. Read `additionalRoleIds` and `additionalRoleNames` in matching order from the user directory. A profile edit leaves roles unchanged.

The API combines grants across the account's roles for the current workspace. Service accounts and accounts restricted to selected assets retain their stricter limits. The migration gives existing identity administrators the following grants explicitly.

| Grant | Access |
|---|---|
| `engineering.manage` | Change equipment profiles, OEM mappings, robot models, engineering records and validation evidence. Requires `registry.read` too. |
| `advisory.manage` | Manage rules, acknowledge events and request self-notifications. Requires `registry.read` too. The channel picker returns approved choices without gateway configuration. |
| `invitations.manage` | Issue workspace invitations within the caller’s delegated permissions and the available seat limit. |

Asset list and detail reads under `/api/v1/assets/` require `registry.read`. The calculation at `POST /kinematics/forward` requires `kinematics.use`. The Rust process remains local to the host.

## Password change and recovery

A signed-in human can submit `currentPassword` and `newPassword` to `POST /password/change`. For assisted recovery, verify the person's identity first. Another administrator issues a single-use token with `POST /users/{id}/recovery` for an enabled human in the same workspace. Deliver it through a private, verified channel. Alternatively, an administrator can request email recovery to the target’s independently verified address using `POST /api/v1/email/recovery/{id}`. The raw token is not returned by this endpoint. See [email administration](../planning/r04-web-email.md). Administrator-issued tokens replace previous tokens and expire after 15 minutes. Optional [self-service recovery](../planning/r04-self-service-recovery.md) uses POST /password/recovery-request with a username and uniform accepted response; it preserves a still-valid token and is unavailable to administrators.

If no administrator can sign in, an authorized deployment operator can recover an enabled administrator from a private, unrecorded interactive console. Configure `AXONFORGE_RECOVERY_ORG`, `AXONFORGE_RECOVERY_WORKSPACE` and `AXONFORGE_RECOVERY_USERNAME` for that administrator. Run `dotnet run --project src/Robotics.Api -- --recover-admin` with the configured registry connection. The command refuses redirected output. Protect the one-time token displayed on screen and clear it after handoff.

For either recovery path, submit `token` and `newPassword` in the JSON body of `POST /password/reset` without a session. Successful change or reset clears the lock and outstanding recovery token and revokes all sessions. Sign in again with the new password. Audit events record the operation and identifiers without credential values.

R04 adds `POST /users/{id}/unlock` with the current record version, scoped actor search (`GET /actors`), and batched historical actor-name resolution (`GET /actor-names?id=...&id=...`). The latter two require a human with identity.manage or registry.read in the current workspace.
