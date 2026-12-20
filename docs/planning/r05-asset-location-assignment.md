# R05/R09 asset location assignment

The existing asset and workspace location registers share a tenant and site. A separate version-checked operation assigns or clears the location without changing an asset site or device authority. The database enforces organization/workspace/site/location integrity and restricts location deletion or relocation while assigned. The asset list/detail return the location ID and support ID sorting; administrators use the shared searchable, same-site lookup. Existing assets remain unassigned after the migration.

API: PUT /api/v1/assets/{id}/location with current version and nullable locationId. The locations list supports siteId (applied before counting, filtering and pagination). Only authorized human administrators may assign. Audit is transactional.

Validation: TypeScript check passed; PostgreSQL tests cover invalid site, unauthorized request, version conflict, deletion conflict and unassignment. Consolidated browser and final release acceptance remain separate. Human federation still depends on an actual identity provider contract.
