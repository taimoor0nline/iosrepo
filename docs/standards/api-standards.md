# API and persistence standards

R02 implements reusable contracts and persistence foundations. Do not introduce separate conventions per module.

## Persistent list contract

Versioned application list endpoints use a maintained per-resource allowlist of sort, search and typed filters. Proposed query parameter names:

| Name | Meaning |
|---|---|
| page, pageSize | 1-based page, 10/25/50/100 with default 25 |
| search | Bounded search term |
| sortBy, sortDirection | Allowed field and asc/desc; stable ID tie-break |
| createdFrom, createdToExclusive | UTC ISO 8601 bounds, inclusive start and exclusive end |
| updatedFrom, updatedToExclusive | Independent UTC bounds |
| createdBy, updatedBy | Authorized immutable principal IDs |
| status | Resource-specific allowed values |

Reject invalid page sizes, sort fields, status values and inverted/empty time ranges with structured validation errors. Missing date bounds are unbounded. UI date selection converts local calendar days using the configured IANA timezone, not fixed 24-hour arithmetic. Compare UTC timestamps. Scope by authenticated tenant/workspace/permissions before filtering or counting. Apply sort/filter before pagination. Return items, page, pageSize, totalCount (filtered count) and unfilteredCount (only within authorized scope). Expose no counts or actor data beyond authorization. Avoid unbounded requests and dynamic SQL.

Use an RFC 9457-style problem details contract for errors, including field validation where appropriate. Publish OpenAPI and cover list behavior with integration tests against PostgreSQL.

## Audit and concurrency

Every applicable persistent business object carries CreatedBy, CreatedAt, UpdatedBy, UpdatedAt and a concurrency token. Use verified authenticated user or service principal IDs and server UTC time. Do not accept audit fields from Create/Edit request DTOs. Creation metadata is immutable. Updated fields reflect last successful mutation (initially creation). Resolve display names without losing stable IDs. For applicable soft deletion, persist DeletedBy and DeletedAt, hide deleted records by default and authorize restoration. Do not soft-delete everything indiscriminately.

Important security and configuration changes emit durable audit events with actor, tenant, target, action, timestamp, correlation and safe change summary; redact secret values. Enforce optimistic concurrency for edits and deletes. Validate input in the application and authorization in the backend; frontend permission checks are for UX only.

## Reliability

Test migrations from an empty database and upgrade paths; indexes for scoped filtering, sorting and audit timestamps; no N+1 identity lookups. Avoid exposing runtime internal details. Integration calls use bounded timeouts, cancellation, safe idempotency and explicit unavailable state. No placeholder successful results.

## Industrial observations and capability

Version equipment profiles and explicit mappings; reference tenant/site/asset and gateway identities. Observations carry declared source kind, equipment/profile revision, UTC sample time and receipt time, sequence/idempotency, channel, unit, value and quality; preserve original meaning, report stale/missing values, and validate against approved mappings. Use scoped authorization for ingestion and data retrieval. No generic arbitrary raw protocol output endpoint or unauthenticated device connection in MMP. Distinguish business record audit timestamps from device measurement times. Keep any future equipment-specific command permissions, capability approval and audited operation contracts separate from observation ingestion and standard CRUD endpoints.
