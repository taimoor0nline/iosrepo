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

public sealed class PostgresChannelRegistry(NpgsqlDataSource source, RegistryDbContext db, TimeProvider clock) : IChannelRegistry
{
    private readonly IdentityWrite writes = new(source,clock);
    private IQueryable<ChannelEntry> Rows(RecordScope scope) => db.Database.SqlQueryRaw<ChannelEntry>("""
        SELECT id AS "Id",asset_id AS "AssetId",gateway_id AS "GatewayId",site_id AS "SiteId",code AS "Code",name AS "Name",
          protocol AS "Protocol",source_ref AS "SourceRef",unit AS "Unit",source_kind AS "SourceKind",min_interval_seconds AS "MinIntervalSeconds",
          lifecycle AS "Lifecycle",approval_reference AS "ApprovalReference",approved_revision AS "ApprovedRevision",
          created_by AS "CreatedBy",created_at AS "CreatedAt",updated_by AS "UpdatedBy",updated_at AS "UpdatedAt",version AS "Version"
        FROM observation_channels WHERE organization_id=@org AND workspace_id=@work
        """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));

    public Task<ChannelEntry?> FindAsync(RecordScope scope, Guid id, CancellationToken ct) => Rows(scope).SingleOrDefaultAsync(x=>x.Id==id,ct);
    public async Task<PageResult<ChannelEntry>> ListAsync(RecordScope scope,DirectoryFilters filters,CancellationToken ct)
    {
        var all = Rows(scope);
        var filtered = filters.Channels(all);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct);
        var count=await filtered.LongCountAsync(ct);
        var items=await filtered.Skip(filters.Query.Offset).Take(filters.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(items,filters.Query.Page,filters.Query.PageSize,count,total);
    }

    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateChannel r,CancellationToken ct)
    {
        var code = IdentityRules.Name(r.Code,64);
        var name = IdentityRules.Name(r.Name);
        var sourceRef = IdentityRules.Name(r.SourceRef,120);
        var unit = IdentityRules.Name(r.Unit,32);
        if (r.Protocol is not ("opc-ua" or "modbus-tcp" or "mqtt" or "modbus-rtu") ||
            r.SourceKind is not ("fixture" or "measured") ||
            r.MinIntervalSeconds is < 1 or > 3600 || r.AssetId==Guid.Empty || r.GatewayId==Guid.Empty ||
            sourceRef.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '_' or '.' or '-')))
            throw new ArgumentException("Invalid read-only channel descriptor.");
        var id = Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            await using var count=new NpgsqlCommand("""
                SELECT count(*) FROM observation_channels WHERE organization_id=@org AND workspace_id=@work
                AND gateway_id=@gateway AND lifecycle<>'retired'
                """,c,tx);
            Scope(count,actor.Scope); count.Parameters.AddWithValue("gateway",r.GatewayId);
            if ((long)(await count.ExecuteScalarAsync(ct))! >= 200) throw new ArgumentException("Gateway channel limit reached.");
            await using var cmd=new NpgsqlCommand("""
                INSERT INTO observation_channels(id,organization_id,workspace_id,site_id,asset_id,gateway_id,code,name,protocol,source_ref,
                    unit,source_kind,min_interval_seconds,lifecycle,created_by,created_at,updated_by,updated_at,version)
                SELECT @id,@org,@work,a.site_id,a.id,e.id,@code,@name,@protocol,@source,@unit,@kind,@interval,'draft',@actor,@now,@actor,@now,@next
                FROM assets a JOIN edges e USING(organization_id,workspace_id,site_id)
                WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@asset AND e.id=@gateway
                """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);
            cmd.Parameters.AddWithValue("asset",r.AssetId); cmd.Parameters.AddWithValue("gateway",r.GatewayId);
            cmd.Parameters.AddWithValue("code",code); cmd.Parameters.AddWithValue("name",name); cmd.Parameters.AddWithValue("protocol",r.Protocol);
            cmd.Parameters.AddWithValue("source",sourceRef); cmd.Parameters.AddWithValue("unit",unit); cmd.Parameters.AddWithValue("kind",r.SourceKind);
            cmd.Parameters.AddWithValue("interval",r.MinIntervalSeconds);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw new KeyNotFoundException();
            return "channel.created";
        },ct);
    }

    public Task<SavedIdentity> ApproveAsync(SessionPrincipal actor,Guid id,ApproveChannel r,CancellationToken ct) =>
        Transition(actor,id,r.Version,IdentityRules.Name(r.ApprovalReference,120),ct);
    public Task<SavedIdentity> RetireAsync(SessionPrincipal actor,Guid id,EdgeVersion r,CancellationToken ct) =>
        Transition(actor,id,r.Version,null,ct);

    private Task<SavedIdentity> Transition(SessionPrincipal actor,Guid id,Guid expected,string? approval,CancellationToken ct) =>
        writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            if(expected==Guid.Empty) throw new ArgumentException("A version is required.");
            await using var cmd=new NpgsqlCommand(approval is null ? """
                UPDATE observation_channels SET lifecycle='retired',updated_by=@actor,updated_at=@now,version=@next
                WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected AND lifecycle<>'retired'
                """ : """
                UPDATE observation_channels SET lifecycle='approved',approved_revision=@next,approval_reference=@approval,
                    updated_by=@actor,updated_at=@now,version=@next
                WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected AND lifecycle='draft'
                """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next); cmd.Parameters.AddWithValue("expected",expected);
            if(approval is not null) cmd.Parameters.AddWithValue("approval",approval);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)
            {
                await using var exists=new NpgsqlCommand("SELECT 1 FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND id=@id",c,tx);
                Scope(exists,actor.Scope); exists.Parameters.AddWithValue("id",id);
                if(await exists.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
                throw new RecordVersionConflictException();
            }
            return approval is null ? "channel.retired" : "channel.approved";
        },ct);

    public async Task<IReadOnlyList<DeviceChannel>?> DeviceChannelsAsync(string? token,CancellationToken ct)
    {
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var identity=await DeviceAccess.AuthenticateAsync(conn,tx,token,ct);
        if(identity is null) return null;
        await using var cmd=new NpgsqlCommand("""
            SELECT id,asset_id,code,protocol,source_ref,unit,source_kind,min_interval_seconds,approved_revision
            FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND gateway_id=@gateway AND site_id=@site
            AND lifecycle='approved' ORDER BY code,id
            """,conn,tx);
        DeviceAccess.Bind(cmd,identity);
        var result=new List<DeviceChannel>();
        await using(var read=await cmd.ExecuteReaderAsync(ct))
            while(await read.ReadAsync(ct))
                result.Add(new(read.GetGuid(0),read.GetGuid(1),read.GetString(2),read.GetString(3),read.GetString(4),read.GetString(5),
                    read.GetString(6),read.GetInt32(7),read.GetGuid(8)));
        await tx.CommitAsync(ct);
        return result;
    }
}
