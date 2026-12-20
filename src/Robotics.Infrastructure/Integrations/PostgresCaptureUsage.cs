using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Integrations;
public sealed class PostgresCaptureUsage(NpgsqlDataSource source,TimeProvider clock):ICaptureUsage
{
    public async Task RecordAsync(SessionPrincipal actor,Guid assetId,Guid channelId,string sourceKind,int samples,CancellationToken ct)
    {
        if(samples is <1 or >10000||sourceKind is not ("fixture" or "measured"))throw new ArgumentException("Invalid capture usage.");
        await using var cmd=source.CreateCommand("""
          INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
          SELECT gen_random_uuid(),@org,@work,@actor,@asset,@channel,@source,@samples,@now
          FROM observation_channels c WHERE c.organization_id=@org AND c.workspace_id=@work AND c.asset_id=@asset AND c.id=@channel AND c.source_kind=@source
          """);
        Scope(cmd,actor.Scope);cmd.Parameters.AddWithValue("actor",actor.ActorId);cmd.Parameters.AddWithValue("asset",assetId);
        cmd.Parameters.AddWithValue("channel",channelId);cmd.Parameters.AddWithValue("source",sourceKind);
        cmd.Parameters.AddWithValue("samples",samples);cmd.Parameters.AddWithValue("now",clock.GetUtcNow());
        if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new KeyNotFoundException();
    }
    public async Task<CaptureUsageReport> ReadAsync(RecordScope scope,DateTimeOffset from,DateTimeOffset toExclusive,CancellationToken ct)
    {
        if(toExclusive<=from||toExclusive-from>TimeSpan.FromDays(31))throw new ArgumentException("Select a nonempty usage range of at most 31 days.");
        await using var cmd=source.CreateCommand("""
          SELECT count(*) FILTER(WHERE source_kind='fixture'),coalesce(sum(samples) FILTER(WHERE source_kind='fixture'),0),
            count(*) FILTER(WHERE source_kind='measured'),coalesce(sum(samples) FILTER(WHERE source_kind='measured'),0)
          FROM simulation_capture_usage WHERE organization_id=@org AND workspace_id=@work AND generated_at>=@from AND generated_at<@to
          """);
        cmd.CommandTimeout=5;Scope(cmd,scope);cmd.Parameters.AddWithValue("from",from.ToUniversalTime());cmd.Parameters.AddWithValue("to",toExclusive.ToUniversalTime());
        await using var row=await cmd.ExecuteReaderAsync(ct);await row.ReadAsync(ct);
        return new(from,toExclusive,row.GetInt64(0),row.GetInt64(1),row.GetInt64(2),row.GetInt64(3));
    }
}
