using Npgsql;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Edge;

internal static class RetentionPurge
{
    internal static async Task<int> DeleteBatchAsync(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,Guid channel,DateTimeOffset cutoff,CancellationToken ct)
    {
            // Same lock as ingestion: persist minimal sequence tombstones before deleting payloads.
            await using var guard=new NpgsqlCommand("SELECT 1 FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND id=@channel FOR UPDATE",c,tx);
            Scope(guard,scope);guard.Parameters.AddWithValue("channel",channel);
            if(await guard.ExecuteScalarAsync(ct) is null)throw new KeyNotFoundException();
            await using var cmd=new NpgsqlCommand("""
              WITH candidates AS (
                SELECT id,channel_id,generation,sequence FROM observations
                WHERE organization_id=@org AND workspace_id=@work AND channel_id=@channel AND observed_at<@cutoff AND received_at<@cutoff
                ORDER BY observed_at,id LIMIT 10000
              ), keys AS (
                INSERT INTO purged_observation_keys(channel_id,generation,sequence)
                SELECT channel_id,generation,sequence FROM candidates
                RETURNING channel_id,generation,sequence
              )
              DELETE FROM observations o USING candidates c,keys k WHERE o.id=c.id AND (c.channel_id,c.generation,c.sequence)=(k.channel_id,k.generation,k.sequence)
              """,c,tx);
            Scope(cmd,scope);cmd.Parameters.AddWithValue("channel",channel);cmd.Parameters.AddWithValue("cutoff",cutoff);
            return await cmd.ExecuteNonQueryAsync(ct);
    }
}
