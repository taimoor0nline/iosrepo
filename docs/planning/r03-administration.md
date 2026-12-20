# R03 standalone identity administration

This change extends the [local identity foundation](r03-identity-iteration.md) with workspace user and role management, permission templates, profiles, session revocation, service credentials and assisted password recovery. See [API usage](../api/local-identity.md), the [contract](../api/registry-contract.openapi.json) and [upgrade procedure](../deployment/postgresql.md).

## Verification

Twenty new HTTP and account tests failed against the foundation before implementation. The combined run exposed a PostgreSQL query parameter collision on the second page of the role list. Named scope parameters now separate organization and workspace values from EF paging arguments.

The local .NET 10 harness passed 56 tests against disposable PostgreSQL 17 databases, including 25 tests added in this iteration. The harness uses cached package substitutions, a different test runner patch and a temporary OpenAPI compilation shim outside the repository. The [first branch CI run](https://github.com/taimoor0nline/iosrepo/actions/runs/50621622058) passed 56 .NET tests on PostgreSQL 16 and 3 Rust tests. Its NuGet audit flagged [GHSA-v5pm-xwqc-g5wc](https://github.com/advisories/GHSA-v5pm-xwqc-g5wc). The follow-up pins Microsoft.OpenApi 2.7.5 and adds a CI test for the generated development document, which requires the actual package. Check the pull request's Build and test workflow for the specific revision before merging.

| Test suite | Evidence |
|---|---|
| PostgresRegistryTests | Fresh migrations and upgrade from the previous identity schema preserve administrator login, authorization and the bootstrap event. |
| AdministrationTests | Role validation, stale writes, profile restrictions, account lifecycle, privilege changes, concurrent last-admin protection, account lockout and credential request limits. |
| DirectoryTests | Workspace and organization separation, correct page counts, search, sorting, audit filters and negative requests. |
| RecoveryTests | Human-only change and recovery, expiry, single use under concurrent requests, session invalidation and the scoped offline recovery service. |
| ServiceAccountTests | Restricted roles, digest storage, concurrent rotation, revocation, isolation and audit events. |
| SessionManagementTests | Active sessions, user and administrator revocation, scope, service restrictions and safe response fields. |

## Remaining boundaries

The standalone API has one initial workspace and one role per account. Recovery requires a trusted human handoff. A separate test with a private pseudo-terminal and disposable PostgreSQL 17 database exercised migration, bootstrap and administrator recovery. Redirected output was refused. The API accepted the token once, rejected replay and the previous password, then accepted the new password. The operational handoff still needs an authorized operator exercise. Reverse-proxy configuration, operational security review, backup restoration and deployment approval remain release work. No equipment connection or control was added.

R04 can use these APIs for the shared web shell and administration grids. R05 owns multiple memberships and integrated identity. R14 owns operational hardening and audit history views.
