# R23 read-only channel template reuse

An authorized administrator can reuse an approved channel descriptor across distinct assets with explicitly selected approved source and target profiles of the same manufacturer/model. The source channel must be at its current approved revision, and both profile revisions and the compatibility reference are persisted in immutable lineage. The target gateway must belong to the target asset site. The new code/name and target gateway signal reference must be supplied explicitly; this does not copy register addresses, approval, credentials, measured samples or any operating rights. Protocol, unit, provenance and minimum interval are inherited. Only a draft is created, requiring a separate target review; retirement of the target profile blocks approval of a pending draft.

The shared channel register exposes an icon action, dedicated form with scoped lookups, and provenance in the read-only detail. Actual manufacturer compatibility and protocol/field acceptance remain equipment-specific gates.

## Approval and retirement

The API serializes approval within a workspace. Only one channel may hold approval for a given gateway, protocol and signal reference. If an older installation contains duplicate approvals, device channel retrieval excludes each conflicting mapping and ingestion rejects those readings. Review the conflicting records and retire obsolete mappings before resuming collection.

When a copied channel becomes the source for another draft, its target profile ID and approved revision must match the selected source profile. Approval rechecks the original channel and source and target profile revisions. Once approved, the new channel has its own target review. Retirement of its target profile stops new device assignments and ingestion for that mapping. Prior observations and approvals remain available for audit. Retire the obsolete channel explicitly before approving a replacement for the same signal.

An offline gateway may still hold its previous, time-limited read lease. On reconnect, a rejected batch requires the existing quarantine and operator review process.
