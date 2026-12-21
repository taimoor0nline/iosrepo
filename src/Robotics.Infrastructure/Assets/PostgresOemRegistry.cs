using System.Data;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Assets;

public sealed class PostgresOemRegistry(NpgsqlDataSource source,TimeProvider clock):IOemRegistry
{
    private readonly IdentityWrite writes=new(source,clock,Permissions.EngineeringManage);
    private sealed record Snapshot(OemRegistry Registry,long Change,int Revision);

    public async Task<OemRegistry> ReadAsync(SessionPrincipal actor,Guid profile,CancellationToken ct)
    {
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var snapshot=await LoadAsync(c,tx,actor,profile,ct);
        await tx.CommitAsync(ct);
        return snapshot.Registry;
    }

    public async Task<OemExport> ExportAsync(SessionPrincipal actor,Guid profile,CancellationToken ct)
    {
        var config=await ReadAsync(actor,profile,ct);
        if(!config.CanExport||config.Active is not {} active)throw new RecordVersionConflictException();
        return new(profile,config.ProfileRevision!.Value,config.Manufacturer!,config.Model!,active.Revision,
            active.Reference,active.ApprovalReference!,active.Parameters,active.Signals);
    }

    public Task<SavedIdentity> ChangeAsync(SessionPrincipal actor,Guid profile,OemChange request,CancellationToken ct)
    {
        var change=OemRules.Validate(request);
        return writes.ExecuteAsync(actor,profile,async(c,tx,now,next)=>{
            // IdentityWrite holds the same workspace lock as equipment and asset edits.
            var snapshot=await LoadAsync(c,tx,actor,profile,ct);
            var current=snapshot.Registry;
            if(current.ProfileRevision!=change.ProfileRevision || current.Version!=change.Version ||
               !current.AllowedActions.Contains(change.Action,StringComparer.Ordinal))throw new RecordVersionConflictException();

            async Task Apply(string sql,Guid id)
            {
                await using var cmd=new NpgsqlCommand(sql,c,tx);
                IdentityWrite.Bind(cmd,actor,id,now,next);
                cmd.Parameters.AddWithValue("profile",profile);
                cmd.Parameters.AddWithValue("approval",change.ProfileRevision);
                cmd.Parameters.AddWithValue("reference",change.Reference);
                cmd.Parameters.AddWithValue("change",checked(snapshot.Change+1));
                if(sql==Insert)
                {
                    cmd.Parameters.AddWithValue("revision",checked(snapshot.Revision+1));
                    cmd.Parameters.AddWithValue("doc",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(
                        new OemDocument(change.Parameters!,change.Signals!)));
                }
                if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            }

            switch(change.Action)
            {
                case "save":
                    if(current.Draft is {} draft)await Apply(Supersede,draft.Id);
                    await Apply(Insert,Guid.NewGuid());
                    break;
                case "approve":
                    if(current.Active is {} active)await Apply(Supersede,active.Id);
                    await Apply(Approve,current.Draft!.Id);
                    break;
                case "discard":await Apply(Retire,current.Draft!.Id);break;
                case "retire":await Apply(Retire,current.Active!.Id);break;
            }
            return "equipment-oem."+change.Action;
        },ct);
    }

    private const string Insert="""
        INSERT INTO oem_profile_revisions(id,organization_id,workspace_id,profile_id,profile_revision,revision,
            version,change_no,state,reference,document,created_by,created_at,updated_by,updated_at)
        VALUES(@id,@org,@work,@profile,@approval,@revision,@next,@change,'draft',@reference,@doc,@actor,@now,@actor,@now)
        """;
    private const string Update="""
        UPDATE oem_profile_revisions SET updated_by=@actor,updated_at=@now,version=@next,change_no=@change,
        """;
    private const string Where="""
         WHERE organization_id=@org AND workspace_id=@work AND profile_id=@profile AND profile_revision=@approval AND id=@id
        """;
    private const string Supersede=Update+"state='superseded',closure_reference=@reference"+Where;
    private const string Retire=Update+"state='retired',closure_reference=@reference"+Where;
    private const string Approve=Update+"state='approved',approval_reference=@reference,approved_by=@actor,approved_at=@now"+Where+
        " AND state='draft' AND created_by<>@actor";

    private static async Task<Snapshot> LoadAsync(NpgsqlConnection c,NpgsqlTransaction tx,SessionPrincipal actor,
        Guid profile,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT p.approved_revision,p.manufacturer,p.model,p.lifecycle='approved' AND a.status<>@inactive
              FROM equipment_profiles p JOIN assets a ON (a.organization_id,a.workspace_id,a.id)=(p.organization_id,p.workspace_id,p.asset_id)
             WHERE p.organization_id=@org AND p.workspace_id=@work AND p.id=@id;
            SELECT id,revision,state,reference,document::text,created_by,created_at,approved_by,approved_at,approval_reference,
                   updated_by,updated_at,closure_reference,version,change_no,profile_revision
              FROM oem_profile_revisions
             WHERE organization_id=@org AND workspace_id=@work AND profile_id=@id
             ORDER BY (state IN ('approved','draft')) DESC,change_no DESC,revision DESC LIMIT 12
            """,c,tx);
        Scope(cmd,actor.Scope);
        cmd.Parameters.AddWithValue("id",profile);
        cmd.Parameters.AddWithValue("inactive",(int)AssetStatus.Inactive);
        await using var r=await cmd.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct))throw new KeyNotFoundException();
        Guid? approval=r.IsDBNull(0)?null:r.GetGuid(0);
        var manufacturer=r.IsDBNull(1)?null:r.GetString(1);
        var model=r.IsDBNull(2)?null:r.GetString(2);
        var available=r.GetBoolean(3)&&approval.HasValue;
        await r.NextResultAsync(ct);
        Guid? version=null;
        long change=0;
        int revision=0;
        OemRevision? active=null,draft=null;
        var history=new List<OemRevision>();
        while(await r.ReadAsync(ct))
        {
            if(r.GetGuid(15)!=approval)throw new RecordVersionConflictException();
            var doc=JsonSerializer.Deserialize<OemDocument>(r.GetString(4))!;
            var item=new OemRevision(r.GetGuid(0),r.GetInt32(1),r.GetString(2),r.GetString(3),doc.Parameters,doc.Signals,
                r.GetGuid(5),r.GetFieldValue<DateTimeOffset>(6),r.IsDBNull(7)?null:r.GetGuid(7),
                r.IsDBNull(8)?null:r.GetFieldValue<DateTimeOffset>(8),r.IsDBNull(9)?null:r.GetString(9),r.GetGuid(10),
                r.GetFieldValue<DateTimeOffset>(11),r.IsDBNull(12)?null:r.GetString(12));
            revision=Math.Max(revision,item.Revision);
            if(r.GetInt64(14)>change){change=r.GetInt64(14);version=r.GetGuid(13);}
            switch(item.State)
            {
                case "approved":active=item;break;
                case "draft":draft=item;break;
                default:if(history.Count<10)history.Add(item);break;
            }
        }
        var actions=OemRules.Actions(available&&actor.HasPermission(Permissions.EngineeringManage),actor.ActorId,draft,active);
        return new(new(profile,approval,manufacturer,model,version,active,draft,history.ToArray(),actions,
            available&&active is not null),change,revision);
    }
}
