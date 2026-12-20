using System.Data;
using Npgsql;
using Robotics.Application.Edge;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Edge;

public sealed class PostgresTelemetryCapacity(NpgsqlDataSource source,TimeProvider clock):ITelemetryCapacity
{
    private const int CountLimit=100000;
    public async Task<TelemetryCapacity> ReadAsync(RecordScope scope,bool workerEnabled,CancellationToken ct)
    {
        var now=clock.GetUtcNow();
        var from=now.AddHours(-24);
        await using var connection=await source.OpenConnectionAsync(ct);
        await using var tx=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using var config=new NpgsqlCommand("""
            WITH channels AS (
              SELECT (86400+c.min_interval_seconds-1)/c.min_interval_seconds AS daily,
                coalesce(r.enabled AND r.schedule_enabled AND NOT r.evidence_hold,false) AS scheduled,
                coalesce(r.evidence_hold,false) AS held
              FROM observation_channels c
              LEFT JOIN telemetry_retention r ON (r.organization_id,r.workspace_id,r.channel_id)=(c.organization_id,c.workspace_id,c.id)
              WHERE c.organization_id=@org AND c.workspace_id=@work AND c.lifecycle='approved'
            )
            SELECT count(*)::bigint,coalesce(sum(daily),0)::bigint,
              count(*) FILTER(WHERE scheduled),count(*) FILTER(WHERE held),
              count(*) FILTER(WHERE NOT scheduled),count(*) FILTER(WHERE scheduled AND daily>@purge)
            FROM channels
            """,connection,tx){CommandTimeout=5};
        Scope(config,scope);config.Parameters.AddWithValue("purge",RetentionRules.BatchLimit);
        long channels,daily,scheduled,held,without,above;
        await using(var row=await config.ExecuteReaderAsync(ct))
        {
            await row.ReadAsync(ct);
            channels=row.GetInt64(0);daily=row.GetInt64(1);scheduled=row.GetInt64(2);held=row.GetInt64(3);
            without=row.GetInt64(4);above=row.GetInt64(5);
        }
        async Task<int> Received(string kind)
        {
            // Bounded retained-row counts by source provenance; no global PostgreSQL size/stat disclosure.
            await using var cmd=new NpgsqlCommand("""
                SELECT count(*)::int FROM (
                  SELECT 1 FROM observations o JOIN observation_channels c
                    ON (o.organization_id,o.workspace_id,o.channel_id)=(c.organization_id,c.workspace_id,c.id)
                  WHERE o.organization_id=@org AND o.workspace_id=@work AND o.received_at>=@from AND o.received_at<@to
                    AND c.source_kind=@kind LIMIT @limit
                ) q
                """,connection,tx){CommandTimeout=5};
            Scope(cmd,scope);cmd.Parameters.AddWithValue("from",from);cmd.Parameters.AddWithValue("to",now);
            cmd.Parameters.AddWithValue("kind",kind);cmd.Parameters.AddWithValue("limit",CountLimit+1);
            return (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        var fixture=await Received("fixture");var measured=await Received("measured");
        await tx.CommitAsync(ct);
        return new(now,from,channels,daily,scheduled,held,without,above,RetentionRules.BatchLimit,
            Math.Min(fixture,CountLimit),Math.Min(measured,CountLimit),fixture>CountLimit,measured>CountLimit,workerEnabled);
    }
}
