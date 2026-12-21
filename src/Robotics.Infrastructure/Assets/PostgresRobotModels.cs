using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;
namespace Robotics.Infrastructure.Assets;
public sealed class PostgresRobotModels(NpgsqlDataSource source,TimeProvider clock):IRobotModels
{
    private readonly IdentityWrite writes=new(source,clock,Permissions.EngineeringManage);
    public async Task<UrdfStructure?> FindAsync(RecordScope scope,Guid id,CancellationToken ct)
    {
        await using var command=source.CreateCommand("""
          SELECT s.structure::text FROM robot_model_structures s JOIN engineering_records e ON (e.organization_id,e.workspace_id,e.id)=(s.organization_id,s.workspace_id,s.record_id)
          WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@id AND e.kind='robot-model' AND e.digest=s.digest
          """);
        Scope(command,scope);command.Parameters.AddWithValue("id",id);
        return await command.ExecuteScalarAsync(ct) is string json?JsonSerializer.Deserialize<UrdfStructure>(json):null;
    }
    public Task<SavedIdentity> AttachAsync(SessionPrincipal actor,Guid id,AttachUrdf r,CancellationToken ct)
    {
        if(r.Version==Guid.Empty)throw new ArgumentException("Version required.");
        var model=UrdfParser.Parse(r.Base64);
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            // The artifact bytes must match the draft record's declared digest; this never approves actuation.
            await using var update=new NpgsqlCommand("""
              UPDATE engineering_records e SET updated_at=@now,updated_by=@actor,version=@next
              WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@id AND e.version=@expected AND e.kind='robot-model' AND e.lifecycle='draft' AND e.digest=@digest
              AND EXISTS(SELECT 1 FROM equipment_profiles p WHERE (p.organization_id,p.workspace_id,p.id,p.approved_revision)=(e.organization_id,e.workspace_id,e.profile_id,e.profile_revision) AND p.lifecycle='approved')
              AND EXISTS(SELECT 1 FROM engineering_records p WHERE (p.organization_id,p.workspace_id,p.id)=(e.organization_id,e.workspace_id,e.project_id) AND p.lifecycle<>'retired')
              """,c,tx);
            IdentityWrite.Bind(update,actor,id,now,next);update.Parameters.AddWithValue("expected",r.Version);update.Parameters.AddWithValue("digest",model.Sha256);
            if(await update.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            await using var insert=new NpgsqlCommand("""
              INSERT INTO robot_model_structures(record_id,organization_id,workspace_id,digest,structure) VALUES(@id,@org,@work,@digest,@structure)
              ON CONFLICT(record_id) DO UPDATE SET digest=EXCLUDED.digest,structure=EXCLUDED.structure
              """,c,tx);
            Scope(insert,actor.Scope);insert.Parameters.AddWithValue("id",id);insert.Parameters.AddWithValue("digest",model.Sha256);
            insert.Parameters.AddWithValue("structure",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(model));
            await insert.ExecuteNonQueryAsync(ct);return "robot-model.urdf-attached";
        },ct);
    }
}
