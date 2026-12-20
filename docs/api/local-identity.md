# R03 local identity: first iteration

This implementation is deliberately limited to standalone local credentials and one initial workspace. R05 will introduce multi-workspace memberships and external identity mapping. No machine-control permission exists.

## Setup

Use a TLS-protected deployment and a configured PostgreSQL connection (`ConnectionStrings__Registry`). Run the existing explicit migration command before starting the API.

On a new identity database only, an authorized deployment administrator sets `AXONFORGE_BOOTSTRAP_ORG`, `AXONFORGE_BOOTSTRAP_WORKSPACE` (nonempty UUIDs), `AXONFORGE_BOOTSTRAP_USERNAME`, `AXONFORGE_BOOTSTRAP_DISPLAY_NAME`, and `AXONFORGE_BOOTSTRAP_PASSWORD` (15–128 characters) through a protected secret injection mechanism, then runs:

    dotnet run --project src/Robotics.Api -- --bootstrap-identity

Remove the password from the process environment immediately afterward. Run this separately from `--migrate`. Bootstrap creates the initial workspace if absent, actor, administrator role and account atomically; concurrent or subsequent bootstrap attempts cannot create additional administrators. Do not expose the command to web clients.

## HTTP

- `POST /api/v1/identity/login`: JSON username and password. Returns opaque token and expiry, or generic 401; globally rate limited per process. Do not put credentials/tokens in URLs, logs or browser persistent storage.
- `GET /api/v1/identity/me`: authenticated actor, scope and permissions.
- `POST /api/v1/identity/logout`: invalidates the current session in PostgreSQL.
- `GET /api/v1/assets/` and `GET /api/v1/assets/{id}`: require registry.read. List filtering and count use the authenticated scope, not client-supplied IDs.
- `POST /kinematics/forward`: now requires kinematics.use. Direct Rust process remains loopback-only.

Send the token as `Authorization: Bearer <token>`. Sessions expire after eight hours; revocation, disabled accounts and current role permissions are checked on every request. Passwords are salted and derived with PBKDF2-SHA512; tokens are persisted only as SHA-256 digests. Login and revocation events are durable and exclude secrets.

This iteration is not full R03 acceptance: user and role management APIs, service identities, password change/recovery, distributed login throttling, administrator lockout protection, comprehensive administration audit and operational security review are still required. It is a foundation for the future R04 same-origin BFF; it is not a production identity service release.
