# R02 — application foundation, iteration 1

This iteration introduces Robotics.Domain and Robotics.Application with one real metadata model and reusable, composable query contracts.

- AssetRecord registers scoped industrial equipment with immutable record/scope/site/code/creation metadata, validated name and registry status, UTC audit timestamps, actor IDs and an application-level optimistic version check.
- ListQuery supports a bounded page size (10/25/50/100, default 25), bounded search, direction and separately validated audit filters. Date ranges use inclusive start and exclusive end.
- AssetLists scopes by backend-authorized organization and workspace before status/search/audit filtering, typed sort and stable ID tie-break. It returns deferred query expressions for scoped count, filtered count and paged results. Search is literal case-sensitive substring matching in the in-memory test provider; PostgreSQL collation/search semantics must be specified and tested when persistence is added.
- AssetFoundationTests exercises validation, audit, concurrency-token rotation, stale edits, workspace/organization isolation, filtering and pagination.

No public application endpoints are added. Inputs to these application methods must be sourced from authenticated and authorized application context when R03 is integrated. Workspace filtering is not a replacement for permission checks, narrower site/actor scopes, database foreign keys or database concurrency enforcement. Asset status is registration metadata, not a statement of physical availability or capability.

## Unfinished R02 acceptance

Implement site, asset/profile, edge and actor persistence models, PostgreSQL mappings, schema constraints and scoped indexes; actual database concurrency, real PostgreSQL migrations and empty/upgrade/integration tests; application persistence and API problem details contracts. Require PostgreSQL translation/materialization, actor and site references and authorization integration before exposing records. Do not mark R02 complete on in-memory tests alone. No machine connection, hardware support or external-product implementation is introduced.

Verification: use the existing repository CI for .NET and Rust. Local SDKs and Docker were unavailable in this working environment.
