# CorePlatform measured usage reconciliation

The existing delivery path posts one nonfinancial usage event per measured
capture. CorePlatform owns invoices, plan pricing, financial settlement and
the usage ledger. This read-only comparison checks the evidence that reaches
that ledger. No action in the comparison charges a customer or issues a credit.

## Product code migration

Set CorePlatform `SaaSDeployment__ProductCode=AXONFORGE`. The commercial
client defaults to the same uppercase value. The product header and the
product codes on lifecycle, entitlement and usage responses must match
exactly. For an older host still pinned to lowercase, explicitly set
`Commercial__ProductCode=axonforge` before upgrading the client. Remove
this override when switching that host to uppercase. There is no automatic
retry under a different product code. Feature and metric codes keep their
existing `axonforge.` prefix.

## Configuration

1. Configure the [commercial integration](int01-int05-integration.md) with
   `UsageDeliveryEnabled`, an approved `UsageMetricCode`, a UTC
   `UsageStartUtc` and one unique tenant mapping per workspace. The product
   key remains in `KeyFile` and needs `product.usage.write` for delivery.
2. To enable readback for a mapping, set
   `Commercial__Mappings__0__UsageReadTokenFile` or its corresponding JSON
   property to a distinct, absolute file path. For integrated Compose, mount
   this file inside the existing private API integration directory. Protect
   it from browser access, other services and source control. Supply a raw
   compact CorePlatform tenant access JWT without the Bearer prefix, at most
   16 KiB including the optional newline. The tenant principal must have the
   `TenantUsageManage` permission policy. The product API key cannot
   substitute for this tenant token.
3. Rotate the token atomically before expiry using the deployment's credential
   manager. The API reopens the file on each comparison. It checks the
   `tenant_id` claim against the configured tenant and rejects expired
   tokens before dispatch. CorePlatform authenticates the token and evaluates
   current tenant permissions. No AxonForge browser credential is forwarded.

## Scheduled backlog delivery

Optional settings on the API and in the production provider setup document:

| Setting under `Commercial` | Default | Accepted range |
| --- | --- | --- |
| `ScheduledUsageWorkspacesPerCycle` | 1 | 1–6 |
| `ScheduledUsageParallelism` | 1 | 1–3, no greater than workspaces per cycle |

When scheduled delivery is enabled, each cycle visits distinct mapped
workspaces in round-robin order. Each workspace keeps its own dependency
scope and the existing five-receipt claim limit. A failed workspace does not
stop the other workspaces. The worker waits 30 seconds after the completed
cycle before starting the next one. Existing receipt claims, expiry, retry
and idempotency remain in the database-backed delivery path.

The maximum is 30 scheduled receipts per cycle and three concurrent scheduled
workspace operations per API instance. Manual submissions and additional API
replicas are outside that per-instance limit. Size replicas and limits against
the provider's actual throughput before production.

## Readback and interpretation

A human administrator with `identity.manage` can request
`GET /api/v1/workspace/usage-reconciliation?from=2026-12-01&to=2026-12-07`.
Use one to 31 inclusive UTC dates ending no later than today. Organization,
workspace, tenant and metric come from the verified session and configuration.
Service and partner accounts cannot perform this operation.

The API compares local measured captures since the configured cutoff with
`GET /api/v1/usage` at the trusted CorePlatform origin using `metricCode`,
`from` and `to`. The provider groups usage by UTC period date, without a
time of day. The local cutoff still applies to the first day. Review unexpected
events on a partial first day against the original migration or rollout records.
The response contains counts only. A result requires at most 10,000 rows on
each side, a provider body no larger than 2 MiB and a five-second read budget.
Narrow the date range if a limit is exceeded.

| Count | Meaning |
|---|---|
| expected | Measured local capture events in the range, excluding fixtures |
| accepted | Locally recorded provider acceptances for this tenant and metric |
| provider | Ledger rows returned for this tenant, metric and date range |
| matched | Exactly one product-app row with the local UUID in compact lowercase form, quantity one, matching UTC period date and local acceptance |
| missing | Local events without a corresponding provider row |
| unexpected | Provider rows with no matching local event ID |
| conflicts | Local events with a changed destination, duplicate provider references, wrong quantity, period or source, or provider evidence without a local acceptance |
| pending | Unaccepted events still within the delivery window for the current destination |
| expired | Unaccepted events past that window |

`matched` requires every event to agree. `empty` means both ledgers were read
and neither contained events. `discrepancy` indicates a mismatch. Unknown states
return null counts so a missing, expired, rejected or mis-scoped credential
cannot appear as zero usage. Concurrent deliveries can produce a transient
difference. Recheck after in-flight delivery completes.

Use the existing usage delivery action to retry eligible events with their
original immutable event IDs. This is a separate, audited, workspace-wide
operation and does not replay accepted events. Do not change the destination
or timestamp to force a submission. Escalate expired, conflicting or unexpectedly
missing accepted records to the authorized CorePlatform operator. Invoice
settlement remains `not-established` for every comparison.
