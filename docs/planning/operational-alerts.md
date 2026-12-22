# INT-40 — Operational alerts and escalation

This is advisory monitoring of existing provider and retention evidence, not a
physical safety, protection or equipment-control channel. The scheduler and
SMTP service are independently off by default. An operator can enable the
scheduler at deployment using `OperationalAlerts__Enabled=true` and configure
`IntervalMinutes` (1–60, default 5) and `EscalationMinutes` (at least the interval,
up to 1440, default 30). Existing protected email configuration is required.
No addresses or credentials belong in source configuration.

A human, non-partner workspace administrator with `identity.manage` must opt
in on Operations → Operational alerts, using their own independently verified
email. No arbitrary email address, other workspace or recipient ID can be set
by the alert API. Each configuration edit requires the last returned version
(null only on initial setup). Disabling the workspace schedule clears its
current monitor snapshot; prior immutable audit and delivery records remain.
An administrator can make themselves the recipient; this preserves the current
incident's deduplication state (notifies the new recipient on the next eligible
stage or incident, not by resending previous stages).

A worker claims at most one due workspace per iteration (15 seconds apart);
concurrent replicas use PostgreSQL row locks with SKIP LOCKED. It reads the
actual scoped recovery evidence using the existing bounded provider and receipt
queries. Four fixed evidence lanes are checked: CorePlatform, Simvora, usage
delivery and scheduled retention. Disabled integrations and routine pending
usage are not alerts; unmapped, inactive, not-entitled, unavailable or throttled
provider states and abnormal usage/overdue retention evidence require attention.
One incident stays open as long as attention is required by that lane, regardless
of the exact attention state. The monitor records one initial notification and
at most one escalation after continuous observed attention reaches the deployed
threshold. New attention after a clear starts a new incident. Disabled evidence
closes the incident with a distinct audit action; it does not establish recovery.
There is no automated repair, physical actuation or acknowledgment claim.

Worker state and encrypted existing outbox insert are atomic; each notification
is queued once per incident stage, with one-hour expiry and existing bounded
SMTP retries. Email is attempted only to an enabled, verified, non-partner
administrator in that workspace. The dispatcher rechecks address, permission,
deployment switch and incident/policy before sending, so queued obsolete or
unapproved messages expire. Already accepted SMTP messages cannot be recalled,
and concurrent policy changes after the final check may not prevent a send.
SMTP acceptance is not proof of inbox delivery; no email notification guarantees
exactly-once delivery. Operations shows current evidence, dates and recorded
notification stages (actual delivery outcome in existing email history).
A monitor outage or loss of SMTP can itself prevent notification: externally
monitor scheduler health and the overdue next-check time; no paging SLA or
production delivery claim is implied. Retain existing independent operator
response and escalation procedures.

GET/PUT `/api/v1/workspace/operational-alerts` are no-store, server-scoped
administrator endpoints. PUT accepts only `enabled` (boolean) and `version`
(UUID or null). The current four-lane snapshot is bounded, and audit events
record actor-less opening, escalation and clearing/disable evidence plus
administrator policy configuration. No global scheduler lease, email address,
provider credentials or other tenant information is returned.
