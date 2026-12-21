# INT-21 reporting performance and recovery

Migration `20261221003500_ScopedReportingIndexes` adds four PostgreSQL indexes.
All start with organization and workspace. The fleet query can look up channels
by asset and lifecycle, unacknowledged advisories by rule and current projects
by profile. Pilot coverage can find reviewed results for a specific project,
test case, case version and category. Profile revision and outcome checks still
apply. The migration adds no index to the raw observations table.

The normal migration transaction builds these indexes and can block writes
to the affected tables. Rehearse the upgrade with representative volumes and
measure build duration, write latency, database size and free space before
scheduling the maintenance window. Downgrading this migration drops just these
indexes. Later migrations can have their own downgrade restrictions.

## Software checks

Use a disposable PostgreSQL test server with database creation permission
configured through `AXONFORGE_TEST_POSTGRES`.

```sh
dotnet test tests/Robotics.Tests --filter FullyQualifiedName~INT21
python3 -m unittest discover -s tests/deploy -p test_qa_load.py
```

The database tests check index upgrade, rollback and reapplication, then
exercise concurrent fleet and telemetry capacity reads in sibling workspaces.
One workspace has ten synthetic readings including one good sample. The other
has none. A separate test temporarily disables new connections to its own
disposable database. It checks that liveness stays available, readiness returns
503, protected reads return no rows and the original session can read again
when the database accepts connections. A separate upgrade test rolls back
one migration and verifies the readiness endpoint returns 503 until the
migration is restored. The API checks the migration IDs required by the
running binary within a three-second database deadline. This permits a
rolling upgrade when the database already has additional migrations.
Readiness alone cannot detect every form of schema or data damage.

The disposable Compose smoke harness runs `tests/deploy/qa_load.py` against
two synthetic organizations with 120 and 40 assets. Each has one project and a
draft software test case. Twelve workers make 480 reads, with 40 per tenant for
each of six operations. The workload covers the asset list, asset detail, fleet,
telemetry capacity, pilot evidence and denial of access to the other project.
No gateway is enrolled in this workload. The separate database test covers
nonempty telemetry.

Both the aggregate and each tenant/operation group must meet the fixture
limits of 1,500 ms at p95 and 10,000 ms maximum. Each sample includes the
HTTP exchange and response checks. Percentiles use nearest rank and limits
apply before rounding. The JSON report includes `byOperationAndTenant`,
`overBudget` and `fixtureBudgetPassed`. An unexpected status, incomplete group,
wrong scope or bad response fails the run.

## Evidence and limits

On 2026-12-21 the three focused tests passed on .NET 10 and PostgreSQL 16.2.
The four Python reporting tests passed with and without interpreter optimization.
One local run of the workload against Kestrel and a disposable database completed
all 480 reads with zero unexpected responses. Overall p95 was 50.61 ms, maximum
186.81 ms and the slowest group p95 was 75.37 ms. All twelve groups passed.
The local run excluded Docker Compose, external providers and equipment.
Production throughput, retention volume, failover and latency targets require
separate testing with the intended deployment topology and traffic.
