# Generic OEM registry

The registry uses the existing equipment profile as its manufacturer, model,
asset, workspace and approval boundary. No vendor-specific schema or executable
plug-in is required to record another model.

## Configure equipment

1. Create or select the asset and create its equipment profile with the
   manufacturer, model, revision and source document. Approve that profile.
2. Under **Equipment profiles**, open **OEM configuration** on its row.
   Enter a source reference and add parameters, signals or both.
3. Save a draft. Have a different administrator review the original equipment
   documentation and approve the draft, or discard it. A replacement draft
   does not change the approved export until approved.
4. Export the approved record as JSON. To reuse values, import the JSON into
   the target profile as a new draft. The target keeps its own identity,
   approval and history. The source approval never transfers.
5. To compare a Modbus TCP signal against a site-owned connector map, follow
   the [offline signal comparison](oem-local-check.md). Keep the local device
   endpoint and credentials on the site host.

## Parameter and signal formats

A parameter has a key, display label, value type, value and optional unit.
Use text for part numbers, decimal number strings for readings and precise
limits, boolean strings for flags, or JSON text for structured values such as
enumerations and calibration tables. Numeric data stays in text form during
transport so importing a JSON export cannot round a large number in JavaScript.

Each signal supplies a key, label, protocol identifier, source reference,
unit and a JSON object in its settings field. This example uses an invented
protocol to illustrate how a manufacturer can document a custom interface.

```json
{
  "parameters": [
    {"key":"drive.rating","label":"Rated power","type":"number","value":"12.500","unit":"kW"},
    {"key":"limits","label":"Operating bands","type":"json","value":"{\"normal\":[18,27],\"unit\":\"C\"}"}
  ],
  "signals": [
    {"key":"bearing.temp","label":"Bearing temperature","protocol":"vendor.example","sourceRef":"bearing-1","unit":"°C","settings":"{\"resolution\":0.01,\"channel\":7}"}
  ]
}
```

Use 1–128 parameters, 1–128 signals, or one nonempty list and one empty list.
Keys start with an ASCII letter and allow letters, digits, dots, underscores
and hyphens. They are unique across both lists without regard to case. Signal
source references must be unique per protocol. Values and settings allow up to
4,096 characters and JSON nesting up to eight levels. The serialized configuration
limit is 64 KiB. Keep credentials, tokens and private keys out of all fields.
The server rejects common credential key names and invalid or duplicate JSON
properties. These controls do not sanitize arbitrary confidential free text.

## Version and access rules

Use GET and POST on `/api/v1/equipment-profiles/{id}/oem`. Read access
requires an internal registry reader. Changes also require `engineering.manage`.
Use the returned `profileRevision` and `version` on every change. A stale
request returns HTTP 409. Refresh before reviewing the next action. The
registry returns current records plus the ten most recent closed revisions.

GET `/api/v1/equipment-profiles/{id}/oem/export` returns only an active approval
on a current profile and an unarchived asset. The export carries no operating
authority. A custom protocol is usable for documentation immediately. Reading
equipment requires a compatible local adapter, approved gateway channel and
approved site-specific mapping. No registry field executes a command.

Apply migration `20261221003700_OemProfileRevisions` and reapply
[restricted runtime grants](int25-release-recovery.md). The migration refuses
to discard populated history on downgrade. New OEM approvals and retirements
invalidate earlier pilot evidence snapshots. Draft changes do not affect
the previous approval. Existing profiles without OEM revisions remain usable.
