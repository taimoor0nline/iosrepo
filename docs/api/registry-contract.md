# Registry API foundation

The following is the internal/query contract to be connected to authenticated endpoints in R03. There is no unauthenticated registry read or write route in R02.

Asset list request fields: `page` (1-based), `pageSize` (10/25/50/100, default 25), `search` (trimmed, maximum 100), `sortBy` (code/name/status/createdAt/updatedAt/createdBy/updatedBy), `sortDirection` (asc/desc), `status` (planned/active/inactive), `createdFrom`, `createdToExclusive`, `updatedFrom`, `updatedToExclusive` (ISO 8601 date/time with explicit offset), `createdBy`, `updatedBy` (nonempty UUIDs). Status is registry metadata, not live operation.

The application returns `PageResult<AssetRecord>`: items, page, pageSize, totalCount (filtered), unfilteredCount (authorized scope). Both counts are long integers; no client-supplied organization/workspace scope or audit fields. Actor and scope must come from verified authorization. The API-side AssetListResponse maps to an explicit AssetListItem DTO (no organization/workspace fields); narrower site/action permissions are R03/R05 gates. In R02 the typed contract is tested directly; the OpenAPI document for the running prototype is accessible at `/openapi/v1.json` in Development only.

Validation failures map to 400 with field errors; stale edits and conflicting identifiers to 409; invalid scoped references to 422; unexpected failures to 500 with no database details. Use Problem Details. R03 will wire these mappings to authorized HTTP handlers. The version field is a UUID concurrency token, not a timestamp or permission.

The [OpenAPI component definitions](registry-contract.openapi.json) are intentionally path-free; they publish the request/response/error schema without claiming that registry endpoints exist.
