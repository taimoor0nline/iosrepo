using Npgsql;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Edge;

// The schedule is authorized by an administrator; a background run is not a human mutation.
// Each transaction claims at most one due policy and persists its own service-run evidence.
public sealed class ScheduledRetentionRunner(NpgsqlDataSource source,TimeProvider clock)
{
    public async Task<bool> RunOneAsync(CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        var now=clock.GetUtcNow();
        await using var read=new NpgsqlCommand("""
            SELECT id,organization_id,workspace_id,channel_id,retention_days,version
            FROM telemetry_retention WHERE enabled AND schedule_enabled AND NOT evidence_hold AND next_scheduled_at<=@now
            ORDER BY next_scheduled_at,id LIMIT 1 FOR UPDATE SKIP LOCKED
            """,c,tx);
        read.Parameters.AddWithValue("now",now);
        Guid id,channel,version;RecordScope scope;int days;
        await using(var row=await read.ExecuteReaderAsync(ct))
        {
            if(!await row.ReadAsync(ct))return false;
            id=row.GetGuid(0);scope=new(row.GetGuid(1),row.GetGuid(2));channel=row.GetGuid(3);days=row.GetInt32(4);version=row.GetGuid(5);
        }
        var cutoff=now.AddDays(-days);
        var purged=await RetentionPurge.DeleteBatchAsync(c,tx,scope,channel,cutoff,ct);
        await using var update=new NpgsqlCommand("""
            UPDATE telemetry_retention SET last_scheduled_at=@now,next_scheduled_at=@now+interval '1 day',
                last_purge_at=@now,total_purged=total_purged+@count
            WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@version;
            INSERT INTO retention_schedule_runs(id,policy_id,policy_version,run_at,cutoff,purged)
            VALUES(@run,@id,@version,@now,@cutoff,@count);
            """,c,tx);
        Scope(update,scope);update.Parameters.AddWithValue("id",id);update.Parameters.AddWithValue("version",version);
        update.Parameters.AddWithValue("now",now);update.Parameters.AddWithValue("count",purged);
        update.Parameters.AddWithValue("cutoff",cutoff);update.Parameters.AddWithValue("run",Guid.NewGuid());
        await update.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        return true;
    }
}
