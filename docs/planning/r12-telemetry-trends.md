# R12 telemetry trends and reports

The existing authorized history export is reused to produce a versioned report for one channel, an explicit UTC range up to seven days and at most 10,000 observations. Buckets are 5, 15 or 60 minutes relative to the requested range. Series are separated by approved revision, source provenance, unit and device generation. Only good-quality values contribute to min/mean/max; uncertain and bad sample counts are reported independently. Empty intervals are not fabricated or interpolated. The report is read-only and restricted to authorized human operators in their workspace.

The shared telemetry grid has an icon action opening a dedicated responsive report page with range controls, a scatter/range graphic, accessible interval selection and JSON export. Parent grid query state is retained. The UI shows actual recorded observations, not live monitoring or simulated values. Hardware camera integration is a separate approved connector gate.
