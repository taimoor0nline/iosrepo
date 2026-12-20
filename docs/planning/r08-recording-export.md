# R08 — bounded telemetry recording export

The authenticated GET /api/v1/observations/recording endpoint captures one
authorized channel and an explicit UTC start-inclusive/end-exclusive interval
of at most 24 hours. It retrieves a repeatable-read snapshot ordered by
observed timestamp and stable ID, rejects captures over 1,000 samples rather
than truncating them, and preserves original observation ID, source kind,
quality, unit, timestamps, approved revision and device generation/sequence.
Replay offsets in milliseconds are relative to the first captured sample.
The envelope is versioned and explicitly identified as recorded telemetry.

The telemetry history grid has a download icon on each row. Use the modal to
select the recording time range; the server revalidates the channel and
range, and the browser downloads the versioned JSON. No playback sample is
resubmitted to the measured telemetry endpoint. The recording is neither a
live measurement nor proof of physical operation.

Tests: PostgreSQL integration with out-of-order fixture ingestion, interval
boundaries, exact offsets, scope denial, 1,000-record bound, provenance and
read-only route; BFF read-only allowlist, connected browser download with
actual disposable-database fixture data. Remaining: retention and storage
policies, larger export jobs, playback visualization/training integration,
and load/operational budget testing.

The [interactive historical playback iteration](r08-recording-playback.md) uses this same read-only endpoint and preserves the original sample provenance.
