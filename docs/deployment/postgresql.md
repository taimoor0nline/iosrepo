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

Tests create databases named `axonforge_r02_<random>` and drop only the databases they created. Never point testing at production infrastructure. Missing test configuration fails tests explicitly. The original kinematics prototype can still run without a registry connection; the registry endpoints are not exposed.

EF Core maps the PostgreSQL schema. Explicit baseline and index migrations are committed in `src/Robotics.Infrastructure/Persistence/Migrations` and recorded in EF's migration history. The R02 schema mapping/snapshot is frozen; create a new version when modifying the model. Npgsql EF Core provider (10.0.0, PostgreSQL license) and ASP.NET Core OpenAPI (10.0.0, MIT) are package dependencies; check transitive dependencies and current security notices during release qualification.
