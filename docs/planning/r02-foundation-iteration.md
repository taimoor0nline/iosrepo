# R02 — application and PostgreSQL foundation

## Delivered implementation

- Domain and application projects provide scoped site, asset, versioned equipment-profile, edge inventory, workspace anchor and stable actor references. Workspace/actor references are persistence prerequisites, not a login or provisioning system.
- EF Core/Npgsql infrastructure includes a PostgreSQL context, two explicit migrations (initial registry schema; indexed list queries), composite workspace-aware foreign keys, unique scoped codes/profile revisions, audit timestamps and database concurrency tokens.
- RegistryStore enforces the supplied authorized scope for tracked find/create/save and writes append-only creation/update evidence atomically with records. It does not permit deletes. A correlation ID is assigned by the application caller. Audit events contain target/action/actor/time, not credentials or user-supplied change details.
- AssetListReader executes all counts and paged rows within one repeatable-read transaction. Search is literal case-sensitive substring matching in PostgreSQL; no unbounded reads, dynamic SQL or in-memory pagination. All filters/counts are scoped before materialization.
- RegistryListRequest centralizes common filters, and AssetListRequest converts the allowlisted fields and timestamp bounds into typed application queries. AssetListResponse explicitly projects permitted response fields. RegistryProblems supplies validation/conflict/reference and safe internal-error response contracts. API configuration wires the persistence services when a registry connection is supplied. Development OpenAPI is available for the existing prototype; the registry contract is documented separately because its protected routes are intentionally not exposed before R03.
- Migrations are explicit and can be applied with the API's maintenance command, not implicitly on request/startup. Run them with a dedicated migration principal, then use a restricted application role.

## Verification

[First PostgreSQL CI acceptance run](https://github.com/taimoor0nline/iosrepo/actions/runs/50547421533) passed all 26 .NET tests (including four actual database tests) and the Rust suite. Final PR checks must also pass before merge. CI starts a disposable PostgreSQL 16 service. Integration tests allocate isolated databases and check empty migration, baseline-to-index upgrade with existing data, entity rehydration, scoped lists/counts and filters, unique/profile and foreign-key scope enforcement, durable audit evidence, and competing updates. Unit tests cover domain and API query/error validation. Tests fail if the PostgreSQL connection is missing; do not replace with an in-memory provider.

## Boundaries

R03 supplies authentication, verified principal/role selection and permission-gated HTTP routes; R05 supplies managed organizations/workspaces and site membership. R06 supplies actual edge enrollment. R09 supplies full asset/retrofit workflows and equipment-specific approvals. The registry does not connect to machinery or grant permission to operate it. Do not deploy the unauthenticated kinematics prototype to a public network.

See [PostgreSQL setup](../deployment/postgresql.md) and [registry contract](../api/registry-contract.md). Mark R02 delivered only after the relevant CI checks pass.
