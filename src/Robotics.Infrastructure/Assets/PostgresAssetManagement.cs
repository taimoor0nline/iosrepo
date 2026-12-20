using Npgsql;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Assets;

// Use the existing workspace edit lock and audit tables. Asset status is metadata,
// never device connectivity or authorization to operate equipment.
public sealed class PostgresAssetManagement(NpgsqlDataSource source,TimeProvider clock) : IAssetManagement
{
    private readonly IdentityWrite writes=new(source,clock);
    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateAsset r,CancellationToken ct)
    {
        var id=Guid.NewGuid();
        var name=IdentityRules.Name(r.Name);var code=IdentityRules.Name(r.Code,64);
        var status=AssetManagementRules.ParseStatus(r.Status);
        if(r.SiteId==Guid.Empty) throw new ArgumentException("Site is required.");
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            await using var cmd=new NpgsqlCommand("""
                INSERT INTO assets(id,organization_id,workspace_id,site_id,code,name,status,created_by,updated_by,created_at,updated_at,version)
                SELECT @id,@org,@work,id,@code,@name,@status,@actor,@actor,@now,@now,@next
                FROM sites WHERE organization_id=@org AND workspace_id=@work AND id=@site
                """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);
            cmd.Parameters.AddWithValue("site",r.SiteId);cmd.Parameters.AddWithValue("code",code);
            cmd.Parameters.AddWithValue("name",name);cmd.Parameters.AddWithValue("status",(int)status);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw new KeyNotFoundException();
            await Audit(c,tx,actor,id,now,"created",ct);
            return "asset.created";
        },ct);
    }
    public Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditAsset r,CancellationToken ct)=>
        Update(actor,id,r.Version,IdentityRules.Name(r.Name),AssetManagementRules.ParseStatus(r.Status),ct);
    public Task<SavedIdentity> ArchiveAsync(SessionPrincipal actor,Guid id,ArchiveAsset r,CancellationToken ct)=>
        Update(actor,id,r.Version,null,AssetStatus.Inactive,ct);
    public Task<SavedIdentity> AssignLocationAsync(SessionPrincipal actor,Guid id,AssignAssetLocation r,CancellationToken ct)=>
        writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            if(r.Version==Guid.Empty||r.LocationId==Guid.Empty) throw new ArgumentException("Invalid version or location.");
            await using var read=new NpgsqlCommand("SELECT site_id,version FROM assets WHERE organization_id=@org AND workspace_id=@work AND id=@id FOR UPDATE",c,tx);
            Scope(read,actor.Scope);read.Parameters.AddWithValue("id",id);
            Guid site;
            await using(var reader=await read.ExecuteReaderAsync(ct))
            {
                if(!await reader.ReadAsync(ct))throw new KeyNotFoundException();
                site=reader.GetGuid(0);
                if(reader.GetGuid(1)!=r.Version)throw new RecordVersionConflictException();
            }
            if(r.LocationId is Guid location)
            {
                await using var check=new NpgsqlCommand("SELECT 1 FROM asset_locations WHERE organization_id=@org AND workspace_id=@work AND site_id=@site AND id=@location",c,tx);
                Scope(check,actor.Scope);check.Parameters.AddWithValue("site",site);check.Parameters.AddWithValue("location",location);
                if(await check.ExecuteScalarAsync(ct) is null)throw new KeyNotFoundException();
            }
            await using var cmd=new NpgsqlCommand("""
                UPDATE assets SET location_id=@location,updated_by=@actor,updated_at=@now,version=@next
                WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected
                """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);
            cmd.Parameters.AddWithValue("location",NpgsqlTypes.NpgsqlDbType.Uuid,(object?)r.LocationId??DBNull.Value);
            cmd.Parameters.AddWithValue("expected",r.Version);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            await Audit(c,tx,actor,id,now,"location",ct);
            return "asset.location";
        },ct);
    private Task<SavedIdentity> Update(SessionPrincipal actor,Guid id,Guid expected,string? name,AssetStatus status,CancellationToken ct)=>
        writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            if(expected==Guid.Empty) throw new ArgumentException("Version is required.");
            await using var cmd=new NpgsqlCommand("""
                UPDATE assets SET name=COALESCE(@name,name),status=@status,updated_by=@actor,updated_at=@now,version=@next
                WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected
                """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);
            cmd.Parameters.AddWithValue("name",NpgsqlTypes.NpgsqlDbType.Text,(object?)name??DBNull.Value);
            cmd.Parameters.AddWithValue("status",(int)status);cmd.Parameters.AddWithValue("expected",expected);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)
            {
                await using var exists=new NpgsqlCommand("SELECT 1 FROM assets WHERE organization_id=@org AND workspace_id=@work AND id=@id",c,tx);
                Scope(exists,actor.Scope);exists.Parameters.AddWithValue("id",id);
                if(await exists.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
                throw new RecordVersionConflictException();
            }
            await Audit(c,tx,actor,id,now,"updated",ct);
            return name is null?"asset.archived":"asset.edited";
        },ct);

    private static async Task Audit(NpgsqlConnection c,NpgsqlTransaction tx,SessionPrincipal actor,Guid id,DateTimeOffset now,string action,CancellationToken ct)
    {
        await using var audit=new NpgsqlCommand("""
            INSERT INTO registry_audit_events(id,organization_id,workspace_id,actor_id,target_id,target_type,action,occurred_at,correlation_id)
            VALUES(@id,@org,@work,@actor,@target,'AssetRecord',@action,@now,@correlation)
            """,c,tx);
        Scope(audit,actor.Scope);audit.Parameters.AddWithValue("id",Guid.NewGuid());audit.Parameters.AddWithValue("actor",actor.ActorId);
        audit.Parameters.AddWithValue("target",id);audit.Parameters.AddWithValue("action",action);audit.Parameters.AddWithValue("now",now);
        audit.Parameters.AddWithValue("correlation",Guid.NewGuid());
        await audit.ExecuteNonQueryAsync(ct);
    }
}
