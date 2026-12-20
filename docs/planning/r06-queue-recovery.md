# R06 — local queue capacity and recovery

The private Unix gateway service account can inspect the queue with `edge-agent queue-status` (count, capacity, blocked/revoked state, and at most ten reviewable sequence/channel/revision/time/quality records; no credential or measurement value). Stop the agent before running local operator commands; the exclusive store lock prevents concurrent state changes.

`AXONFORGE_EDGE_QUEUE_LIMIT=1024 edge-agent queue-configure` persists an explicit capacity between 64 and 4096, without dropping pending records. The default remains 64 and the state file has a hard 2 MiB bound. Sizing depends on approved channel collection intervals, maximum expected outage and disk budget. This file-based queue is not yet a high-rate industrial historian; benchmark the selected gateway before changing production capacity.

A blocked or revoked gateway allows a local operator to submit `{ "sequence": 12, "reasonReference": "incident-123" }` via stdin to `edge-agent queue-quarantine`. Only a selected sequence from the head batch may be removed. The private archive contains the original identity and observation with the operator's reference; archive persistence precedes removal, reattempt requires the exact same evidence, and no data is resubmitted under a new generation. This is a quarantine decision, not proof of which sample caused an upstream batch rejection. Archive retention and protected operator review are deployment responsibilities.

Software implementation only; final CI, crash/failure-injection, capacity and hardware acceptance are deferred to consolidated validation. No machine commands are introduced.
