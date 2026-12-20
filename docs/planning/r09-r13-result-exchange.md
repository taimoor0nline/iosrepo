# R09–R13 iteration: traceable templates, offline results and commercial policy

- R09: from an approved equipment profile, an administrator may explicitly select a target asset, new revision and compatibility review reference. Only manufacturer/model/name and document specification are copied; the new row is a draft with immutable lineage and independent review. No machine capability, channel, sensor serial, approval or safety authorization is copied. An administrator must verify actual target compatibility against OEM documentation. This does not create a manufacturer-certified template.
- R10: a normalized external simulation result (not a live Simvora API contract) can be imported into the existing validation evidence register. The server validates exact scope, current approved profile revision, source classification, UTC date, outcome and bounded inputs; record and SHA-256-verified original JSON bytes commit together in one transaction. Duplicate record codes return conflict; reconcile by locating the existing code. A stored imported result cannot be edited, but may be reviewed or retired.
- R11: external inspection/perception results have their own category and source. They are reported external evidence, never measured hardware evidence, camera streaming or automatic maintenance/safety control.
- R12: the shared evidence grid has a dedicated upload page, displays reported provenance/outcome, and supports a scoped, digest-checked exact-byte download. No embedded arbitrary external content or proxy; downloaded bytes are not executed. The shared profile grid has an icon action and compact reuse dialog. Existing server pagination, filters, audit fields and permissions apply.
- R13: opt-in `Commercial__EnforceSimulationCapture=true` gates only the existing offline simulation capture export on the verified feature selected by `Commercial__FeatureCode`. Operators must register and configure that feature in their CorePlatform deployment. Enabled integration and workspace mapping are mandatory; inactive/unentitled/unmapped returns 403; outage or unverified response returns 503. Standalone default is unchanged. Authentication, read-only observation, recovery, evidence access and safe local functions are not subject to this gate. Ceiling is not interpreted as a billing quota. Usage reporting/billing, vendor write contracts and live CorePlatform acceptance remain pending.

## Version 1 offline exchange manifest

The upstream application or an authorized operator translates an exported report to this **AxonForge-specific** JSON envelope. It is not claimed to be an existing Simvora or camera API. Obtain the IDs from the AxonForge project and profile details/API. Example placeholders must be replaced with real scoped IDs:

```json
{
  "schemaVersion": 1,
  "resultKind": "simulation",
  "projectId": "11111111-1111-4111-8111-111111111111",
  "profileRevision": "22222222-2222-4222-8222-222222222222",
  "code": "LAB-SIM-001",
  "name": "Offline virtual commissioning review",
  "externalResultId": "External report 123",
  "summary": "Reported test outcome and limits",
  "outcome": "pass",
  "occurredAt": "2026-12-20T09:00:00Z"
}
```

For an external inspection report use `resultKind: "inspection"`. Allowed outcome strings: pass/fail/blocked; these are **reported**, not verified conclusions. Unique properties only; unknown fields rejected; UTC timestamp bound by server time. Upload JSON via Validation evidence → Import result, or POST base64 of exact JSON bytes (1–16 KiB) to `/api/v1/engineering/validation/import-result`. Physical measurements, signatures, live launch capabilities and producer authentication are not established by a digest. The existing 16 MiB per-workspace small-evidence quota applies.

## Acceptance boundary

PostgreSQL API tests and browser integration tests use virtual machine metadata, external-result fixtures, and a loopback commercial provider. Actual vendor templates/OEM sign-off, provider-generated result contracts and live launch, authenticated live camera feeds, real external analysis, and tenant commercial configuration/usage accounting require separate acceptance. No physical commands added.
