using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Assets;
public sealed class PostgresEngineeringRecords(NpgsqlDataSource source,RegistryDbContext db,TimeProvider clock):IEngineeringRecords
{
    private readonly IdentityWrite writes=new(source,clock);
    private IQueryable<EngineeringEntry> Rows(RecordScope scope,string kind)=>db.Database.SqlQueryRaw<EngineeringEntry>("""
      SELECT e.id AS "Id",e.kind AS "Kind",e.project_id AS "ProjectId",p.code AS "ProjectCode",e.profile_id AS "ProfileId",e.profile_revision AS "ProfileRevision",
      e.code AS "Code",e.name AS "Name",e.reference AS "Reference",e.detail AS "Detail",e.category AS "Category",e.quantity AS "Quantity",
      e.unit AS "Unit",e.outcome AS "Outcome",e.digest AS "Digest",e.occurred_at AS "OccurredAt",
      e.evidence_source AS "EvidenceSource",e.lifecycle AS "Lifecycle",e.review_reference AS "ReviewReference",e.reviewed_by AS "ReviewedBy",e.reviewed_at AS "ReviewedAt",
      e.created_by AS "CreatedBy",e.created_at AS "CreatedAt",e.updated_by AS "UpdatedBy",e.updated_at AS "UpdatedAt",e.version AS "Version"
      FROM engineering_records e LEFT JOIN engineering_records p ON (p.organization_id,p.workspace_id,p.id)=(e.organization_id,e.workspace_id,e.project_id)
      WHERE e.organization_id=@org AND e.workspace_id=@work AND e.kind=@kind
      """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId),new NpgsqlParameter("kind",EngineeringRules.Kind(kind)));
    public Task<EngineeringEntry?> FindAsync(RecordScope scope,string kind,Guid id,CancellationToken ct)=>Rows(scope,kind).SingleOrDefaultAsync(x=>x.Id==id,ct);
    public async Task<PageResult<EngineeringEntry>> ListAsync(RecordScope scope,string kind,DirectoryFilters filters,CancellationToken ct)
    {
        var all=Rows(scope,kind);var filtered=filters.Engineering(all);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct);var count=await filtered.LongCountAsync(ct);
        var rows=await filtered.Skip(filters.Query.Offset).Take(filters.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);return new(rows,filters.Query.Page,filters.Query.PageSize,count,total);
    }
    private static void BindData(NpgsqlCommand c,EngineeringInput r)
    {
        c.Parameters.AddWithValue("code",r.Code);c.Parameters.AddWithValue("name",r.Name);c.Parameters.AddWithValue("reference",r.Reference);c.Parameters.AddWithValue("detail",r.Detail);
        c.Parameters.AddWithValue("category",NpgsqlDbType.Varchar,(object?)r.Category??DBNull.Value);
        c.Parameters.AddWithValue("quantity",NpgsqlDbType.Numeric,(object?)r.Quantity??DBNull.Value);
        c.Parameters.AddWithValue("unit",NpgsqlDbType.Varchar,(object?)r.Unit??DBNull.Value);
        c.Parameters.AddWithValue("outcome",NpgsqlDbType.Varchar,(object?)r.Outcome??DBNull.Value);
        c.Parameters.AddWithValue("digest",NpgsqlDbType.Varchar,(object?)r.Digest??DBNull.Value);
        c.Parameters.AddWithValue("occurred",NpgsqlDbType.TimestampTz,(object?)r.OccurredAt?.ToUniversalTime()??DBNull.Value);
        c.Parameters.AddWithValue("source",NpgsqlDbType.Varchar,(object?)r.EvidenceSource??DBNull.Value);
    }
    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,string kind,CreateEngineeringRecord r,CancellationToken ct)
    {
        var data=EngineeringRules.Validate(kind,r.Data,clock.GetUtcNow());
        if(kind=="project"?(r.ProfileId is null||r.ProjectId is not null):(r.ProjectId is null||r.ProfileId is not null))throw new ArgumentException("Select an approved profile for a project, or an existing project for an engineering record.");
        var id=Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            var parent=kind=="project"?
              "SELECT NULL::uuid AS project_id,id AS profile_id,approved_revision AS profile_revision FROM equipment_profiles WHERE organization_id=@org AND workspace_id=@work AND id=@parent AND lifecycle='approved'":
              "SELECT e.id AS project_id,e.profile_id,e.profile_revision FROM engineering_records e JOIN equipment_profiles p ON (p.organization_id,p.workspace_id,p.id,p.approved_revision)=(e.organization_id,e.workspace_id,e.profile_id,e.profile_revision) WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@parent AND e.kind='project' AND e.lifecycle<>'retired' AND p.lifecycle='approved'";
            await using var cmd=new NpgsqlCommand($"""
              INSERT INTO engineering_records(id,organization_id,workspace_id,kind,project_id,profile_id,profile_revision,code,name,reference,detail,category,quantity,unit,outcome,digest,occurred_at,evidence_source,lifecycle,created_by,created_at,updated_by,updated_at,version)
              SELECT @id,@org,@work,@kind,project_id,profile_id,profile_revision,@code,@name,@reference,@detail,@category,@quantity,@unit,@outcome,@digest,@occurred,@source,'draft',@actor,@now,@actor,@now,@next FROM ({parent}) parent
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);BindData(cmd,data);cmd.Parameters.AddWithValue("kind",kind);cmd.Parameters.AddWithValue("parent",r.ProfileId??r.ProjectId!.Value);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new KeyNotFoundException();
            return "engineering-record.created";
        },ct);
    }
    public Task<SavedIdentity> EditAsync(SessionPrincipal actor,string kind,Guid id,EditEngineeringRecord r,CancellationToken ct)=>
      Change(actor,kind,id,r.Version,"edited",EngineeringRules.Validate(kind,r.Data,clock.GetUtcNow()),null,ct);
    public Task<SavedIdentity> ReviewAsync(SessionPrincipal actor,string kind,Guid id,ReviewEngineeringRecord r,CancellationToken ct)=>
      Change(actor,kind,id,r.Version,"reviewed",null,IdentityRules.Name(r.ReviewReference,120),ct);
    public Task<SavedIdentity> RetireAsync(SessionPrincipal actor,string kind,Guid id,ChangeEquipmentProfile r,CancellationToken ct)=>
      Change(actor,kind,id,r.Version,"retired",null,null,ct);
    private Task<SavedIdentity> Change(SessionPrincipal actor,string kind,Guid id,Guid version,string action,EngineeringInput? data,string? reference,CancellationToken ct)
    {
        EngineeringRules.Kind(kind);if(version==Guid.Empty)throw new ArgumentException("Version is required.");
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            var update=action switch {
                "edited"=>"code=@code,name=@name,reference=@reference,detail=@detail,category=@category,quantity=@quantity,unit=@unit,outcome=@outcome,digest=@digest,occurred_at=@occurred,evidence_source=@source",
                "reviewed"=>"lifecycle='reviewed',review_reference=@review,reviewed_by=@actor,reviewed_at=@now",
                _=>"lifecycle='retired'"};
            var condition=action=="retired"?"e.lifecycle<>'retired'":"""
              e.lifecycle='draft' AND EXISTS(SELECT 1 FROM equipment_profiles p WHERE (p.organization_id,p.workspace_id,p.id,p.approved_revision)=(e.organization_id,e.workspace_id,e.profile_id,e.profile_revision) AND p.lifecycle='approved')
              AND (e.project_id IS NULL OR EXISTS(SELECT 1 FROM engineering_records p WHERE (p.organization_id,p.workspace_id,p.id)=(e.organization_id,e.workspace_id,e.project_id) AND p.lifecycle<>'retired'))
              """;
            if(kind=="validation"&&action=="reviewed")condition+=" AND e.evidence_source IS NOT NULL";
            await using var cmd=new NpgsqlCommand($"UPDATE engineering_records e SET {update},updated_by=@actor,updated_at=@now,version=@next WHERE e.organization_id=@org AND e.workspace_id=@work AND e.kind=@kind AND e.id=@id AND e.version=@expected AND {condition}",c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("kind",kind);cmd.Parameters.AddWithValue("expected",version);
            if(data is not null)BindData(cmd,data);if(reference is not null)cmd.Parameters.AddWithValue("review",reference);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1){
                await using var exists=new NpgsqlCommand("SELECT 1 FROM engineering_records WHERE organization_id=@org AND workspace_id=@work AND kind=@kind AND id=@id",c,tx);
                Scope(exists,actor.Scope);exists.Parameters.AddWithValue("kind",kind);exists.Parameters.AddWithValue("id",id);
                if(await exists.ExecuteScalarAsync(ct) is null)throw new KeyNotFoundException();throw new RecordVersionConflictException();
            }
            if(kind=="robot-model"&&action=="edited"&&data is not null){
                await using var stale=new NpgsqlCommand("DELETE FROM robot_model_structures WHERE organization_id=@org AND workspace_id=@work AND record_id=@id AND digest<>@digest",c,tx);
                Scope(stale,actor.Scope);stale.Parameters.AddWithValue("id",id);stale.Parameters.AddWithValue("digest",data.Digest!);await stale.ExecuteNonQueryAsync(ct);
            }
            return "engineering-record."+action;
        },ct);
    }
}
