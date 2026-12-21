using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Edge;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Persistence;

namespace Robotics.Infrastructure.Edge;

public sealed class PostgresObservationStore(NpgsqlDataSource source,RegistryDbContext db,TimeProvider clock) : IObservationStore
{
    public async Task<ObservationReceipt?> IngestAsync(string? token,ObservationBatch batch,CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        var identity=await DeviceAccess.AuthenticateAsync(c,tx,token,ct);
        if(identity is null) return null;
        if(batch.Samples is not {Length:>=1 and <=10}) throw new ArgumentException("Provide 1–10 observations.");
        var received=clock.GetUtcNow();
        var samples=batch.Samples.Select(s=>
        {
            if(s is null || s.ChannelId==Guid.Empty || s.ApprovedRevision==Guid.Empty || s.Sequence<=0 ||
                !double.IsFinite(s.Value) || s.Quality is not ("good" or "uncertain" or "bad"))
                throw new ArgumentException("Invalid observation.");
            var observed=ObservationTime.Parse(s.ObservedAt);
            if(observed<received.AddDays(-7)||observed>received.AddMinutes(5))
                throw new ArgumentException("Observation is outside the seven-day replay window or future tolerance.");
            return (Sample:s,Observed:observed);
        }).OrderBy(s=>s.Sample.ChannelId).ThenBy(s=>s.Observed).ToArray();

        var accepted=0; var duplicates=0;
        foreach(var (s,observed) in samples)
        {
            // Lock in deterministic channel order. Parallel batches and approval retirement
            // cannot race deduplication, time spacing, revision validation or inserts.
            await using var mapping=new NpgsqlCommand($"""
                SELECT min_interval_seconds FROM observation_channels ch
                WHERE organization_id=@org AND workspace_id=@work AND gateway_id=@gateway AND site_id=@site
                AND id=@channel AND lifecycle='approved' AND approved_revision=@revision
                AND {DeviceAccess.EligibleMapping} FOR UPDATE OF ch
                """,c,tx);
            DeviceAccess.Bind(mapping,identity);
            mapping.Parameters.AddWithValue("channel",s.ChannelId); mapping.Parameters.AddWithValue("revision",s.ApprovedRevision);
            if(await mapping.ExecuteScalarAsync(ct) is not int interval) throw new KeyNotFoundException();
            await using var repeat=new NpgsqlCommand("""
                SELECT observed_at=@observed AND value=@value AND quality=@quality AND approved_revision=@revision
                FROM observations WHERE channel_id=@channel AND generation=@generation AND sequence=@sequence
                """,c,tx);
            BindSample(repeat,s,observed,identity);
            if(await repeat.ExecuteScalarAsync(ct) is bool same)
            {
                if(!same) throw new RecordVersionConflictException();
                duplicates++; continue;
            }
            await using var purged=new NpgsqlCommand("SELECT 1 FROM purged_observation_keys WHERE channel_id=@channel AND generation=@generation AND sequence=@sequence",c,tx);
            purged.Parameters.AddWithValue("channel",s.ChannelId);purged.Parameters.AddWithValue("generation",identity.Generation);purged.Parameters.AddWithValue("sequence",s.Sequence);
            if(await purged.ExecuteScalarAsync(ct) is not null)throw new RecordVersionConflictException();
            await using var spacing=new NpgsqlCommand("""
                SELECT 1 FROM observations WHERE channel_id=@channel
                AND observed_at>@earliest AND observed_at<@latest LIMIT 1
                """,c,tx);
            spacing.Parameters.AddWithValue("channel",s.ChannelId);
            spacing.Parameters.AddWithValue("earliest",observed.AddSeconds(-interval));
            spacing.Parameters.AddWithValue("latest",observed.AddSeconds(interval));
            if(await spacing.ExecuteScalarAsync(ct) is not null) throw new RecordVersionConflictException();
            await using var insert=new NpgsqlCommand("""
                INSERT INTO observations(id,organization_id,workspace_id,channel_id,approved_revision,generation,sequence,observed_at,received_at,value,quality)
                VALUES(@id,@org,@work,@channel,@revision,@generation,@sequence,@observed,@received,@value,@quality)
                """,c,tx);
            BindSample(insert,s,observed,identity);
            DeviceAccess.Bind(insert,identity);
            var observationId=Guid.NewGuid();
            insert.Parameters.AddWithValue("id",observationId); insert.Parameters.AddWithValue("received",received);
            await insert.ExecuteNonQueryAsync(ct);
            if(AdvisoryRules.IsFreshGood(s.Quality,observed,received))
                await PostgresAdvisoryMonitoring.EvaluateAsync(c,tx,identity,s,observationId,observed,received,ct);
            accepted++;
        }
        await tx.CommitAsync(ct);
        return new(accepted,duplicates);
    }

    private static void BindSample(NpgsqlCommand cmd,ObservationInput s,DateTimeOffset observed,DeviceIdentity device)
    {
        cmd.Parameters.AddWithValue("channel",s.ChannelId); cmd.Parameters.AddWithValue("revision",s.ApprovedRevision);
        cmd.Parameters.AddWithValue("generation",device.Generation); cmd.Parameters.AddWithValue("sequence",s.Sequence);
        cmd.Parameters.AddWithValue("observed",observed); cmd.Parameters.AddWithValue("value",s.Value);
        cmd.Parameters.AddWithValue("quality",s.Quality);
    }

    private IQueryable<ObservationEntry> Rows(RecordScope scope) => db.Database.SqlQueryRaw<ObservationEntry>("""
            SELECT o.id AS "Id",o.channel_id AS "ChannelId",o.approved_revision AS "ApprovedRevision",
                c.asset_id AS "AssetId",c.gateway_id AS "GatewayId",c.site_id AS "SiteId",c.code AS "ChannelCode",
                c.protocol AS "Protocol",c.source_kind AS "SourceKind",c.unit AS "Unit",o.generation AS "Generation",
                o.sequence AS "Sequence",o.observed_at AS "ObservedAt",o.received_at AS "ReceivedAt",o.value AS "Value",o.quality AS "Quality"
            FROM observations o JOIN observation_channels c ON (c.organization_id,c.workspace_id,c.id)=(o.organization_id,o.workspace_id,o.channel_id)
            WHERE o.organization_id=@org AND o.workspace_id=@work
            """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));

    public Task<ObservationRecording> RecordAsync(RecordScope scope,Guid channelId,DateRange range,CancellationToken ct)=>
        CaptureAsync(scope,channelId,range,false,ct);
    public Task<ObservationRecording> ExportAsync(RecordScope scope,Guid channelId,DateRange range,CancellationToken ct)=>
        CaptureAsync(scope,channelId,range,true,ct);
    private async Task<ObservationRecording> CaptureAsync(RecordScope scope,Guid channelId,DateRange range,bool export,CancellationToken ct)
    {
        var limit=export?10000:1000;var hours=export?168:24;
        if(channelId==Guid.Empty || range.From is not { } from || range.ToExclusive is not { } to ||
            to-from>TimeSpan.FromHours(hours))
            throw new ArgumentException($"Capture requires a channel and a nonempty time range of at most {hours} hours.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var channels=db.Database.SqlQueryRaw<Guid>("""
            SELECT id AS "Value" FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND id=@channel
            """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId),
            new NpgsqlParameter("channel",channelId));
        if(!await channels.AnyAsync(ct)) throw new KeyNotFoundException();
        var rows=await Rows(scope).Where(o=>o.ChannelId==channelId && o.ObservedAt>=from && o.ObservedAt<to)
            .OrderBy(o=>o.ObservedAt).ThenBy(o=>o.Id).Take(limit+1).ToListAsync(ct);
        if(rows.Count>limit) throw new ArgumentException($"Capture exceeds {limit} observations; choose a shorter time range.");
        var first=rows.Count==0?from:rows[0].ObservedAt;
        var entries=rows.Select(row=>new RecordedObservation((row.ObservedAt-first).Ticks/TimeSpan.TicksPerMillisecond,row)).ToArray();
        await tx.CommitAsync(ct);
        return new(1,export?"recorded-telemetry-export":"recorded-telemetry",channelId,from,to,clock.GetUtcNow(),entries);
    }

    public async Task<PageResult<ObservationEntry>> ReadAsync(RecordScope scope,ObservationFilters f,CancellationToken ct)
    {
        var all=Rows(scope);
        var rows=all;
        if(f.ChannelId is { } channel) rows=rows.Where(x=>x.ChannelId==channel);
        if(f.Range.From is { } from) rows=rows.Where(x=>x.ObservedAt>=from);
        if(f.Range.ToExclusive is { } to) rows=rows.Where(x=>x.ObservedAt<to);
        if(f.Quality is { } quality)
        {
            if(quality is not ("good" or "uncertain" or "bad")) throw new ArgumentException("Invalid observation quality.");
            rows=rows.Where(x=>x.Quality==quality);
        }
        if(f.Query.Search?.ToLowerInvariant() is { } term)
            rows=rows.Where(x=>x.ChannelCode.ToLower().Contains(term)||x.Protocol.ToLower().Contains(term));
        IOrderedQueryable<ObservationEntry> Sort<T>(System.Linq.Expressions.Expression<Func<ObservationEntry,T>> selector)=>
            (f.Descending?rows.OrderByDescending(selector):rows.OrderBy(selector)).ThenBy(x=>x.Id);
        var sorted=f.SortBy switch
        {
            "observedAt"=>Sort(x=>x.ObservedAt), "receivedAt"=>Sort(x=>x.ReceivedAt),
            "channelCode"=>Sort(x=>x.ChannelCode), "quality"=>Sort(x=>x.Quality),
            "value"=>Sort(x=>x.Value), _=>throw new ArgumentException("Invalid observation sort field.")
        };
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct);var count=await rows.LongCountAsync(ct);
        var items=await sorted.Skip(f.Query.Offset).Take(f.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(items,f.Query.Page,f.Query.PageSize,count,total);
    }
}
