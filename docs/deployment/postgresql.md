# PostgreSQL development and migration

Requirements: .NET 10 SDK, PostgreSQL 16 test/development instance and a database created by its administrator. Keep PostgreSQL private. Use an application-specific database; avoid superuser credentials in the running API.

Set `ConnectionStrings__Registry` to a connection string supplied securely through environment/secrets configuration and apply schema migrations explicitly:

```sh
dotnet run --project src/Robotics.Api -- --migrate
```

The command exits after migrations. It does not seed tenants, actors or passwords. Run with a dedicated schema migration account; use a restricted account for the API. Do not run migrations against a customer database without backup, review and approved maintenance. Do not roll back the baseline (would remove all registry tables).

CI provides `AXONFORGE_TEST_POSTGRES` pointing to its disposable PostgreSQL server. To run the integration suite locally, set that variable to a separate test-only server with permission to create/delete uniquely named databases, then run:

```sh
dotnet test tests/Robotics.Tests
```

Tests create databases named `axonforge_r02_<random>` and drop only the databases they created. Never point testing at production infrastructure. Missing test configuration fails tests explicitly. The API can start without a registry connection, but local identity and registry endpoints are unavailable and protected kinematics requests are denied. Configure and bootstrap local identity before API use.

EF Core maps the PostgreSQL schema. Explicit baseline, index, local identity, identity administration, email outbox and workspace administration migrations are committed in `src/Robotics.Infrastructure/Persistence/Migrations` and recorded in EF's migration history. The R02 schema mapping/snapshot is frozen; create a new version when modifying the model. Npgsql EF Core provider (10.0.0, PostgreSQL license) and ASP.NET Core OpenAPI (10.0.0, MIT) are package dependencies; check transitive dependencies and current security notices during release qualification.

## R03 upgrade

Migration `20261220000400_IdentityAdministration` updates the existing identity tables in place. It allows accounts without passwords for service and retired identities, adds recovery, lockout and retirement fields, and indexes scoped role and audit queries. Existing human credentials, workspace assignments, sessions and event records remain in the database.

Back up the database and stop earlier API instances before migrating. Run the migration command above, start the matching API and verify the existing administrator can sign in. Only a fresh identity installation needs [bootstrap](../api/local-identity.md). Never start the older API against passwordless accounts. Downgrade discards recovery and lockout state and is blocked when service or retired identities exist. Use a reviewed backup restore procedure for a full rollback.

## R04 upgrade

Migration `20261220000500_EmailOutbox` adds the verified-email field and scoped encrypted delivery queue without changing existing credentials. Email is disabled by default. Back up first, migrate, then deploy matching API and web versions. The downgrade refuses to discard queued or historical messages or verified recipients. See [R04 deployment](../planning/r04-web-email.md).


## R05 upgrade

Migration `20261220000600_WorkspaceAdministration` preserves existing account/database scopes and assets. It creates organization/workspace catalogs with generated display labels for previously provisioned scopes, audited customer/teams/locations/partners and scoped assignments. It adds optional site/customer linkage and CorePlatform binding metadata. Bootstrapping a fresh installation is still one-time; additional scopes use the deployment-only provisioning command. Do not downgrade a database containing partner restrictions; the migration refuses to remove them to prevent widened authorization. See [R05 setup](../planning/r05-workspaces.md).

## INT-34 audit integrity and runtime privileges

Migration `20261222000600_AppendOnlyAudit` preserves existing history and prevents
ordinary SQL updates, deletes and truncation of identity events, registry audit
events, purged observation keys and retention run history. It also closes the
truncate path for the existing immutable pilot, evidence and simulation usage
tables. Inserts, queries and the approved observation retention workflow remain
available.

Apply migrations using the dedicated schema owner, then reapply
`deploy/runtime-grants.sql` using that owner before starting the matching API
with its dedicated non-owner login. The grant preflight rejects excessive
existing effective privileges, including column-level or PUBLIC grants that
permit rewriting immutable history. Correct unexpected grants explicitly
rather than bypassing the check. Run `tests/deploy/runtime-permissions.sql`
against a migrated disposable database to verify the restricted login's actual
append and mutation permissions, not only its grant inventory.

These protections prevent accidental or unauthorized DML changes under the
normal application and restricted login; they are not cryptographic signing
or an immutable backup. Database owners and superusers can still alter
schema/triggers, and a compromised runtime writer could append false events.
Restrict privileged database access, monitor it independently, protect backups,
and send records to an independently controlled audit archive where required.

## INT-40–42 controlled operational upgrades

The operational alert and edge configuration release migrations retain
existing workspaces, credentials and read-only device behavior. Stop old API
replicas before applying migrations, reapply runtime grants and run the
restricted-role permission probes against a disposable restored registry.
The alert policy has mutable current state; edge release metadata is
append-only. Signed deliveries allow only acknowledgement timestamp
updates by the application role. The migration owner and runtime role
must remain separate. Backups, migration state, operational key custody,
and externally supervised recovery acceptance are independent controls.
