# R06 offline observation iteration

The agent caches the approved gateway channel identifiers/revisions after a
signed configuration refresh and authenticated TLS request. Cache validity is
bounded by the signed configuration expiration. Local samples must match a
cached approved revision, a finite numeric value, valid quality, the supported
timestamp window and the approved minimum interval. The cloud derives provenance
from the approved mapping; the local sample cannot set it.

A trusted local adapter running under the gateway service account can pass a
single observation envelope through standard input to `edge-agent queue`.
The same private state lock as enrollment and synchronization serializes
access. Use scheduled `once` cycles for this interface; a continuously running
agent holds that lock and must integrate its protocol source internally (R07).
The queue input contains channelId, approvedRevision, observedAt, value and
quality. This is an observation-only interface, not a PLC/actuator interface.

The private atomic state persists up to 64 observations, separate monotonically
increasing observation sequence and per-channel collection cursors. It rejects
new data at capacity instead of silently dropping older samples. Heartbeat
sequences remain independent. Each synchronization uploads up to 10 records
using the original sequence. A lost response retains all pending observations;
the existing PostgreSQL ingestion idempotency recognizes duplicate retries.
Only an accepted/duplicate receipt accounting for the entire batch permits
local removal. Non-retryable rejection preserves data and returns queue-blocked;
subsequent heartbeats report degraded status. On revocation, credentials and
configuration are removed, pending evidence remains in private state; archive
the state through an authorized local incident/recovery workflow before
re-enrollment. No pending data is automatically uploaded under a new generation.

The acceptance fixture intentionally disconnects the TLS bridge, enqueues two
fixture observations across agent process restarts, rejects unapproved channel
and revision, invalid quality and duplicate sample time, reconnects, loses the
first successful upload receipt, replays, and verifies exactly two database
rows with fixture provenance. The Rust capacity test checks refusal at the
bound and persistence of sequence across serialization and drain.

Remaining: integrate actual protocol acquisition into the running service,
operationally size and monitor the spool, provide operator review/recovery for
permanently rejected/expired envelopes, and validate physical gateway/OT
deployment independently. No physical equipment is operated by these tests.
