# INT-35 — Site-selected vision model releases

The existing [external vision report contract](int12-int18-software.md#site-selected-vision-provider)
and [offline accuracy evaluator](vision-accuracy.md) remain the source of truth.
A site can now qualify a private, revisioned selection using the exact approved
provider/camera configuration and held-out evidence, then use that selection to
bound future report conversion and camera exposure checks. This workflow does
not run inference, deploy third-party models, read remote camera streams or
enable equipment commands.

## Prepare a release

Retain the existing provider approval, frozen evaluation plan, independent
labels and raw provider reports. Only `held-out` evaluations meeting all
configured thresholds are eligible. A software `fixture` evaluation never
qualifies. The site reviewer must independently verify the actual model artifact
digest, licensing, camera identity and consent, frame provenance,
representativeness and separation from training/tuning; these are declarations
in the supplied metadata, not authenticated measurements.

An authorized site owner records the exact bytes reviewed in a private
`review.json`. Example structure (digest placeholders must be replaced):

```json
{
  "schemaVersion": 1,
  "revision": 1,
  "releaseReference": "release-01",
  "approvalReference": "site-model-review-01",
  "validUntil": "2026-12-30T12:00:00Z",
  "inputSha256": {
    "config": "<sha256 of approval.json>",
    "plan": "<sha256 of plan.json>",
    "labels": "<sha256 of labels.json>",
    "reports": "<sha256 of reports.json>"
  },
  "cameraConfigSha256": null
}
```

Choose a unique revision and reference through site change control. The validity
window must be current and no longer than the provider's original consent.
References are bounded identifiers, not credentials. For a local V4L2 exposure
check, set `cameraConfigSha256` to the exact digest of that separate approved
configuration, whose project, profile revision, camera and consent references
must match. Its consent further limits release validity. Remote provider
deployments leave this field null.

Use `sha256sum` on the exact bytes before recording the independent review.
Protect all inputs and outputs from other accounts; the tool requires absolute
paths to owner-private regular files. Qualify into a fresh file, not the active
selection path:

```sh
umask 077
python3 tools/integration/vision_release.py qualify \
  --config /private/approval.json --plan /private/plan.json \
  --labels /private/labels.json --reports /private/reports.json \
  --review /private/review.json > /private/candidate.json
```

Supply `--camera /private/camera.json` as well when the review pins a local camera.
Exit 0 emits a qualified selection with exact evidence digests, selected
model/version/hash, camera scope, approval and label-review references, frozen
minimums, validity and selection time. Exit 1 with no selection means fixture
evidence or failed thresholds. Exit 2 means invalid or inaccessible inputs.

Only after success should the authorized owner archive the previous selection
and promote the new file using their protected deployment/change-control
process. Track revision/reference uniqueness, file ownership, approval custody
and rollback history externally. The selection is not a signed certificate, and
the tool does not maintain an automatic active-release database or anti-rollback
counter. An operator may requalify a different version or camera under a new
review and new evidence.

## Use the selected release

```sh
python3 tools/integration/vision_report.py \
  --config /private/approval.json --selection /private/active-selection.json \
  --report /private/result.json
python3 tools/integration/camera_inspect.py \
  --config /private/camera.json --selection /private/active-selection.json
```

The report adapter checks the current selected policy's exact bytes and model,
camera and consent binding. Results predating the selected release are rejected.
The local camera adapter verifies the exact configuration and selection before
capture and again before manifest emission. It still needs explicit V4L2 consent
and performs only the original exposure check. A provider-only selection does
not authorize local capture. Both selected-mode manifests retain the revision
and selection-file digest in their summary without altering the import schema.
The existing manual import and independent review boundaries are unchanged.

Legacy invocations without `--selection` retain their original policy-only
behavior for compatibility. Configure the selected path explicitly for this
workflow. This is an operator-side acceptance gate, not centrally enforced
authorization for arbitrary external-result imports.

## Monitor accuracy

Freeze a fresh independent held-out sample and plan, use the same approved
provider configuration, and gather reports produced after selection. The new
dataset reference and frame digests must not reuse the original qualification
dataset; its exact baseline labels are retained privately for comparison.
Every configured minimum must be at least as strict as the selected release's
frozen minimum. Run:

```sh
python3 tools/integration/vision_release.py monitor \
  --selection /private/active-selection.json --config /private/approval.json \
  --baseline-labels /private/labels.json --plan /private/monitor-plan.json \
  --labels /private/monitor-labels.json --reports /private/monitor-reports.json
```

Exit 0 reports `within-thresholds`; exit 1 reports `review-required` with aggregate
metrics and failed requirements; exit 2 rejects invalid documents without a
score. In a failed review, the owner must suspend reliance on the model and
review or withdraw the active selection. There is no autonomous deployment
switching, scheduled monitoring service or automatic machine action. Separate
monitor runs are retained and independently reviewed by the site; the adapter
does not track a global replay registry or automatically revoke a selection.

## Evidence

Eight synthetic regression tests cover qualification, fixture/failure refusal,
tampered inputs, camera/model/consent binding, post-selection report conversion,
accuracy deterioration, minimums and baseline reuse, and local capture guards.
The 56-test integration suite ran successfully. No physical camera, selected
customer model, independently reviewed real dataset, inference server or
provider credentials were available; actual performance and site acceptance
remain pending.
