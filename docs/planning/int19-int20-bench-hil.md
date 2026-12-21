# INT-19 / INT-20 — reported bench and HIL result exchange

Software-only implementation. Neither qualified hardware, independent protective
functions nor actual measurements are provided by these changes.

Use the existing **Validation → Import external result** screen or the authorized
`POST /api/v1/engineering/validation/import-result` endpoint with the same
`{"base64":"..."}` request. Version 1 simulation and inspection manifests
remain supported. The new `bench` and `hil` kinds require:

- exact existing project ID/version, approved equipment profile revision, and
  independently reviewed test-case ID/version of the same category;
- reported external run, rig, procedure, calibration and rollback references;
- explicit UTC start/end times in order, ending no later than receipt and no
  more than seven days apart;
- declared measured provenance and 1–32 unique measurements with a name, unit,
  decimal observed value, and inclusive minimum and maximum.

The manifest is strict JSON (16 KiB maximum). Additional or duplicated
properties are rejected. AxonForge computes `pass` only when every supplied
reading is within its supplied limits and `fail` otherwise. The limits and
readings are operator/provider-reported; the comparison is not an approved
operating envelope or verification of measurement origin. Missing or invalid
data is rejected rather than treated as a pass. Not-executed cases continue to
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
