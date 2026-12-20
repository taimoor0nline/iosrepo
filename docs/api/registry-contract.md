# Registry API foundation

The R02 query contract is now connected to authenticated asset list/detail routes in R03. Later iterations extend the API with scoped asset mutation, location assignment, telemetry and engineering workflows. See [local identity](local-identity.md).

Asset list request fields: `page` (1-based), `pageSize` (10/25/50/100, default 25), `search` (trimmed, maximum 100), `sortBy` (code/name/status/createdAt/updatedAt/createdBy/updatedBy/locationId), `sortDirection` (asc/desc), `status` (planned/active/inactive), `createdFrom`, `createdToExclusive`, `updatedFrom`, `updatedToExclusive` (ISO 8601 date/time with explicit offset), `createdBy`, `updatedBy` (nonempty UUIDs). Status is registry metadata, not live operation.

The application returns `PageResult<AssetRecord>`: items, page, pageSize, totalCount (filtered), unfilteredCount (authorized scope). Both counts are long integers; no client-supplied organization/workspace scope or audit fields. Actor and scope must come from verified authorization. The API-side AssetListResponse maps to an explicit AssetListItem DTO (no organization/workspace fields); narrower site/action permissions are R03/R05 gates. The typed contract and scoped HTTP reads are covered by integration tests. The development OpenAPI route now requires authentication.

Validation failures map to 400 with field errors; stale edits and conflicting identifiers to 409; invalid scoped references to 422; unexpected failures to 500 with no database details. Use Problem Details. R03 wires validation mapping to the authorized asset list handler; later asset mutations use the scoped version and audit contracts. The version field is a UUID concurrency token, not a timestamp or permission.

The [OpenAPI contract](registry-contract.openapi.json) includes the authenticated asset-read and local session endpoints, query filters and response schemas.

For integration consumers, use the [read-only Python SDK](../../sdk/python/README.md). The OpenAPI contract includes the newer asset location, export, trend, approved handoff/capture and stored evidence routes. External CorePlatform keys remain limited to asset read operations. Other OpenAPI surfaces may also be discovered through the authenticated development endpoint.
