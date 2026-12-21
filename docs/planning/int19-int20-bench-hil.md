# INT-19 / INT-20 — reported bench, HIL and site result exchange

Software-only implementation. Neither qualified hardware, independent protective
functions nor actual measurements are provided by these changes.

Use the existing **Validation → Import external result** screen or the authorized
`POST /api/v1/engineering/validation/import-result` endpoint with the same
`{"base64":"..."}` request. Version 1 simulation and inspection manifests
remain supported. The `bench`, `hil` and `site` kinds require the following fields.

- exact existing project ID/version, approved equipment profile revision, and
  independently reviewed test-case ID/version of the same category;
- a `siteId` for a `site` result only. The server checks the project asset's
  registered site in the import transaction and rejects archived assets
- reported external run, rig, procedure, calibration and rollback references;
- explicit UTC start/end times in order, ending no later than receipt and no
  more than seven days apart;
- declared measured provenance and 1–32 unique measurements with a name, unit,
  decimal observed value, and inclusive minimum and maximum.

The manifest is strict JSON (16 KiB maximum). Additional or duplicated
properties are rejected. Every measurement must round-trip as an exact .NET
decimal. If a reported reading or limit would round or underflow, the entire
import is rejected. AxonForge computes `pass` only when every supplied
reading is within its supplied limits and `fail` otherwise. The limits and
readings are operator/provider-reported; the comparison is not an approved
operating envelope or verification of measurement origin. Missing or invalid
data blocks import. Not-executed cases continue to
use the existing blocked evidence workflow.

Create, case-link and original artifact retention (SHA-256, storage quota,
audit record) are one workspace-scoped transaction. A stale or mismatched case
cannot leave an unlinked result behind. The record is a draft; independent
review rechecks the current case/version and retained bytes. An imported manifest
cannot be edited or replaced by an arbitrary attachment with a reserved filename.
The pilot report remains a documentation coverage report, not physical
acceptance. No device connection, control command, hardware test or automated
physical acceptance has been added.

## Acceptance gates

The instrument/rig selection, actual test procedure and limit approval,
calibration, operator authorization, isolation, measured collection, independent
verification and supervised commissioning are external gates. Software fixtures
exercise the schema and persistence against a disposable database; they are
never production measured evidence.
