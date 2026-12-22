# INT-17 · Offline vision accuracy

Use `tools/integration/vision_accuracy.py` to compare a selected provider's
frame-level inspection decisions with independent labels. The tool reads
metadata locally. The provider runs inference. The output contains aggregate
scores and file digests. It cannot authorize a deployment, a camera or a machine.

## Prepare a review

1. Select the model release, camera, project and revision under the
   [existing provider approval](int12-int18-software.md#site-selected-vision-provider).
   Keep the exact approval JSON as `config.json`. Existing consent and time limits apply.
2. Have an independent reviewer label a set of frames excluded from training
   and tuning. Include both acceptable and defective examples representative
   of operating conditions. Keep the labels separate from the provider.
3. Freeze the sample set and acceptance plan before inference. Record the
   plan digest under independent change control. Compute the exact file digests
   with `sha256sum config.json labels.json`. Reformatting changes the digest.
4. Collect a JSON array of the original provider reports in `reports.json`.
   Use the same preprocessed frame bytes for the label and report digests.
   Every frame needs one decision, including explicit `blocked` results.
   Use the raw reports described in the provider approval guide. The inspection
   manifests produced for UI import have a different schema.

The following **synthetic** example illustrates the fields. Replace the digest
placeholders with 64 lowercase hexadecimal digits. Use `fixture` for software
exercises or `held-out` for independently reviewed evaluation data in both
documents. The site owner sets all minimums. No defaults are supplied.

### labels.json

```json
{
  "schemaVersion": 1,
  "sourceKind": "fixture",
  "datasetReference": "fixture-set-01",
  "reviewReference": "fixture-review-01",
  "projectId": "11111111-1111-4111-8111-111111111111",
  "profileRevision": "22222222-2222-4222-8222-222222222222",
  "cameraId": "fixture-camera",
  "consentReference": "fixture-consent",
  "labels": {
    "<first-frame-sha256>": "pass",
    "<second-frame-sha256>": "fail"
  }
}
```

The four scope fields must match the approval. Each reference uses 1–120
ASCII letters, digits, dots, underscores, colons or hyphens. A label must be
`pass` or `fail`. Duplicate JSON keys, unexpected fields, reused result IDs,
unknown frames and missing decisions invalidate the evaluation.

### plan.json

```json
{
  "schemaVersion": 1,
  "sourceKind": "fixture",
  "configSha256": "<config-file-sha256>",
  "labelsSha256": "<labels-file-sha256>",
  "minSamplesPerClass": 1,
  "minAccuracyBps": 9000,
  "minCoverageBps": 9500,
  "minPassRecallBps": 9000,
  "minFailRecallBps": 9900
}
```

Minimum rates use integer basis points from 1 to 10000. For example, 9900
means 99%. Each class must have at least the specified number of reviewed
frames, from 1 to 5000. An evaluation can contain at most 10000 frames.

## Run and interpret

Use absolute paths to private regular files owned by the service account,
mode 0600. The size limits are 8 KiB each for config and plan, 2 MiB for
labels and 16 MiB for reports.

```sh
python3 tools/integration/vision_accuracy.py \
  --config /private/config.json --plan /private/plan.json \
  --labels /private/labels.json --reports /private/reports.json
```

The confusion matrix rows are independent labels. Its columns are provider
decisions. The `fail` row and `pass` column count missed defects. A `blocked`
decision lowers both accuracy and coverage, and counts as a miss for the
expected class. All scores use a 0–1 scale. Precision is null for an unpredicted
class. F1 is zero for that class. Thresholds use exact counts before rounding.

| Exit | Meaning |
| --- | --- |
| 0 | All configured minimums met for the stated source |
| 1 | Valid comparison with one or more missed minimums in `failedRequirements` |
| 2 | Invalid or inaccessible inputs. No score emitted |

Retain the output, four inputs and independent plan record privately. Verify
identity, label quality, held-out status and model provenance during review.
File digests bind the supplied bytes. They cannot establish who created them,
whether training data overlaps the evaluation set or whether the provider
actually processed the declared frames. Fixture scores measure software
behavior only. Actual model acceptance requires approved customer data.

For a site-controlled release qualification, selected camera/model conversion
and fresh post-selection accuracy review, see [INT-35 model releases](vision-model-release.md).
