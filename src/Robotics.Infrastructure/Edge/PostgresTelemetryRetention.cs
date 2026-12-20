using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;
namespace Robotics.Infrastructure.Edge;
public sealed class PostgresTelemetryRetention(NpgsqlDataSource source,RegistryDbContext db,TimeProvider clock):ITelemetryRetention
{
    private readonly IdentityWrite writes=new(source,clock);
    private IQueryable<RetentionPolicy> Rows(RecordScope scope)=>db.Database.SqlQueryRaw<RetentionPolicy>("""
      SELECT r.id AS "Id",r.channel_id AS "ChannelId",c.code AS "ChannelCode",r.retention_days AS "RetentionDays",r.enabled AS "Enabled",
      r.last_purge_at AS "LastPurgeAt",r.total_purged AS "TotalPurged",r.created_by AS "CreatedBy",r.created_at AS "CreatedAt",
      r.updated_by AS "UpdatedBy",r.updated_at AS "UpdatedAt",r.version AS "Version"
      FROM telemetry_retention r JOIN observation_channels c ON (r.organization_id,r.workspace_id,r.channel_id)=(c.organization_id,c.workspace_id,c.id)
      WHERE r.organization_id=@org AND r.workspace_id=@work
      """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));
    public async Task<PageResult<RetentionPolicy>> ListAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct)
    {
        var all=Rows(scope);var filtered=f.Retention(all);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct);var count=await filtered.LongCountAsync(ct);
        var page=await filtered.Skip(f.Query.Offset).Take(f.Query.PageSize).ToListAsync(ct);await tx.CommitAsync(ct);
        return new(page,f.Query.Page,f.Query.PageSize,count,total);
    }
    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateRetentionPolicy r,CancellationToken ct)
    {
        RetentionRules.Validate(r.RetentionDays);if(r.ChannelId==Guid.Empty)throw new ArgumentException("Channel required.");
        var id=Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            await using var cmd=new NpgsqlCommand("""
              INSERT INTO telemetry_retention(id,organization_id,workspace_id,channel_id,retention_days,enabled,created_by,created_at,updated_by,updated_at,version)
              SELECT @id,@org,@work,id,@days,@enabled,@actor,@now,@actor,@now,@next FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND id=@channel
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("channel",r.ChannelId);cmd.Parameters.AddWithValue("days",r.RetentionDays);cmd.Parameters.AddWithValue("enabled",r.Enabled);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new KeyNotFoundException();return "telemetry-retention.created";
        },ct);
    }
    public Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditRetentionPolicy r,CancellationToken ct)
    {
        RetentionRules.Validate(r.RetentionDays);if(r.Version==Guid.Empty)throw new ArgumentException("Version required.");
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            await using var cmd=new NpgsqlCommand("""
              UPDATE telemetry_retention SET retention_days=@days,enabled=@enabled,version=@next,updated_by=@actor,updated_at=@now
              WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("days",r.RetentionDays);cmd.Parameters.AddWithValue("enabled",r.Enabled);cmd.Parameters.AddWithValue("expected",r.Version);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();return "telemetry-retention.edited";
        },ct);
    }
    public async Task<RetentionPreview> PreviewAsync(RecordScope scope,Guid id,CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using var read=new NpgsqlCommand("SELECT channel_id,retention_days,version FROM telemetry_retention WHERE organization_id=@org AND workspace_id=@work AND id=@id AND enabled",c,tx);
        Scope(read,scope);read.Parameters.AddWithValue("id",id);Guid channel,version;int days;
        await using(var row=await read.ExecuteReaderAsync(ct)){if(!await row.ReadAsync(ct))throw new KeyNotFoundException();channel=row.GetGuid(0);days=row.GetInt32(1);version=row.GetGuid(2);}
        var cutoff=clock.GetUtcNow().AddDays(-days);
        await using var count=new NpgsqlCommand("""
          SELECT count(*) FROM (SELECT 1 FROM observations WHERE organization_id=@org AND workspace_id=@work AND channel_id=@channel AND observed_at<@cutoff AND received_at<@cutoff LIMIT 10001) q
          """,c,tx);
        Scope(count,scope);count.Parameters.AddWithValue("channel",channel);count.Parameters.AddWithValue("cutoff",cutoff);
        var n=Convert.ToInt32(await count.ExecuteScalarAsync(ct));await tx.CommitAsync(ct);
        return new(id,version,cutoff,Math.Min(n,RetentionRules.BatchLimit),n>RetentionRules.BatchLimit);
    }
    public async Task<RetentionReceipt> PurgeAsync(SessionPrincipal actor,Guid id,PurgeRetention r,CancellationToken ct)
    {
        if(r.Confirmation!="PURGE"||r.Version==Guid.Empty)throw new ArgumentException("Explicit PURGE confirmation and current policy revision required.");
        int purged=0;DateTimeOffset cutoff=default;
        var saved=await writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            await using var policy=new NpgsqlCommand("""
              SELECT channel_id,retention_days FROM telemetry_retention WHERE organization_id=@org AND workspace_id=@work AND id=@id AND enabled AND version=@expected FOR UPDATE
              """,c,tx);
            Scope(policy,actor.Scope);policy.Parameters.AddWithValue("id",id);policy.Parameters.AddWithValue("expected",r.Version);Guid channel;int days;
            await using(var row=await policy.ExecuteReaderAsync(ct)){if(!await row.ReadAsync(ct))throw new RecordVersionConflictException();channel=row.GetGuid(0);days=row.GetInt32(1);}
            var latest=now.AddDays(-days);
            cutoff=r.Cutoff.ToUniversalTime();
            if(cutoff>latest||cutoff<latest.AddMinutes(-10))throw new ArgumentException("Refresh the retention preview before purging.");
            // Same lock as ingestion: persist minimal sequence tombstones before deleting payloads.
            await using var guard=new NpgsqlCommand("SELECT 1 FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND id=@channel FOR UPDATE",c,tx);
            Scope(guard,actor.Scope);guard.Parameters.AddWithValue("channel",channel);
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
            Scope(cmd,actor.Scope);cmd.Parameters.AddWithValue("channel",channel);cmd.Parameters.AddWithValue("cutoff",cutoff);
            purged=await cmd.ExecuteNonQueryAsync(ct);
            await using var update=new NpgsqlCommand("""
              UPDATE telemetry_retention SET total_purged=total_purged+@count,last_purge_at=@now,version=@next,updated_by=@actor,updated_at=@now
              WHERE organization_id=@org AND workspace_id=@work AND id=@id
              """,c,tx);
            IdentityWrite.Bind(update,actor,id,now,next);update.Parameters.AddWithValue("count",purged);await update.ExecuteNonQueryAsync(ct);
            return "telemetry-retention.purged";
        },ct);
        return new(saved.Id,saved.Version,purged,cutoff);
    }
}
