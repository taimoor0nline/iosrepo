# R08 — bounded historical telemetry playback

The telemetry history grid now exposes a playback icon in addition to view and
JSON download. Both actions use the same authorized, versioned recording GET
endpoint and 24-hour/1,000-sample selection, rather than duplicating telemetry
storage or calling the device ingestion API.

Playback shows the selected original sample value/unit, quality, provenance,
observed and received timestamps, approved revision, sequence and capture time.
A scrubber can inspect any record, and an elapsed-offset clock supports pause,
start/resume and 1×, 10×, 60× playback speeds. Hidden tabs pause the player.
The player selects the latest existing record at each elapsed offset; it does
not invent interpolated values or combine records across channels. Manual
scrubbing retains access to distinct observations that share the same offset.
Empty ranges have an explicit no-data state. No recorded data is posted as new
measurements, and playback is not a physical simulation or control command.

Verification uses deterministic timing tests and the real PostgreSQL-backed
browser recording fixture with two samples, including distinct quality,
6-second recorded separation, scrub and accelerated playback. Browser replay
must make no HTTP mutations.

Remaining R08: retention policy and deletion controls, storage/load budgets and
larger/asynchronous exports. Integration of replay with monitoring analysis or
external Simvora scenarios remains R10/R11 work; it is not part of this player.
