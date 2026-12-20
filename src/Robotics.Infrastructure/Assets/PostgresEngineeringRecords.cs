using System.Data;
using System.Text.Json;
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
      e.evidence_source AS "EvidenceSource",EXISTS(SELECT 1 FROM stored_evidence_artifacts a WHERE a.record_id=e.id AND a.filename IN ('simulation-result.json','inspection-result.json','virtual-authority-rehearsal.json')) AS "ImportedResult",e.copied_from_id AS "CopiedFromId",e.copy_reference AS "CopyReference",e.lifecycle AS "Lifecycle",e.review_reference AS "ReviewReference",e.reviewed_by AS "ReviewedBy",e.reviewed_at AS "ReviewedAt",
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
    public async Task<PilotEvidenceReport?> PilotReportAsync(RecordScope scope,Guid projectId,CancellationToken ct)
    {
        await using var connection=await source.OpenConnectionAsync(ct);
        await using var tx=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        Guid profile,revision,asset;string code,projectLifecycle,profileLifecycle;
        await using(var cmd=new NpgsqlCommand("""
          SELECT e.code,e.lifecycle,e.profile_id,e.profile_revision,p.lifecycle,p.asset_id
          FROM engineering_records e JOIN equipment_profiles p
            ON (p.organization_id,p.workspace_id,p.id)=(e.organization_id,e.workspace_id,e.profile_id)
          WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@id AND e.kind='project'
          """,connection,tx)){
            Scope(cmd,scope);cmd.Parameters.AddWithValue("id",projectId);
            await using var r=await cmd.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct))return null;
            code=r.GetString(0);projectLifecycle=r.GetString(1);profile=r.GetGuid(2);revision=r.GetGuid(3);
            profileLifecycle=r.GetString(4);asset=r.GetGuid(5);
        }
        var checkedGates=new Dictionary<string,PilotGate>(StringComparer.Ordinal);
        await using(var cmd=new NpgsqlCommand("""
          SELECT category,count(*) FILTER (WHERE lifecycle='reviewed' AND outcome='pass'),
            count(*) FILTER (WHERE lifecycle='reviewed' AND outcome<>'pass'),
            count(*) FILTER (WHERE lifecycle='draft'),count(*) FILTER (WHERE lifecycle='retired')
          FROM engineering_records
          WHERE organization_id=@org AND workspace_id=@work AND project_id=@id AND profile_id=@profile AND profile_revision=@revision
            AND kind='checklist' GROUP BY category
          """,connection,tx)){
            Scope(cmd,scope);cmd.Parameters.AddWithValue("id",projectId);cmd.Parameters.AddWithValue("profile",profile);cmd.Parameters.AddWithValue("revision",revision);
            await using var r=await cmd.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct)){if(!r.IsDBNull(0)){var c=r.GetString(0);checkedGates[c]=new(c,r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetInt64(4));}}
        }
        var validation=new List<PilotValidationGroup>();
        await using(var cmd=new NpgsqlCommand("""
          SELECT category,evidence_source,lifecycle,outcome,count(*) FROM engineering_records
          WHERE organization_id=@org AND workspace_id=@work AND project_id=@id AND profile_id=@profile AND profile_revision=@revision AND kind='validation'
          GROUP BY category,evidence_source,lifecycle,outcome ORDER BY category,evidence_source,lifecycle,outcome
          """,connection,tx)){
            Scope(cmd,scope);cmd.Parameters.AddWithValue("id",projectId);cmd.Parameters.AddWithValue("profile",profile);cmd.Parameters.AddWithValue("revision",revision);
            await using var r=await cmd.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))validation.Add(new(r.IsDBNull(0)?"unclassified":r.GetString(0),r.IsDBNull(1)?null:r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4)));
        }
        var gates=PilotEvidenceRequirements.Categories.Select(c=>checkedGates.GetValueOrDefault(c)??new(c,0,0,0,0)).ToArray();
        await tx.CommitAsync(ct);
        return new(1,"pilot-documentation-evidence",clock.GetUtcNow(),projectId,code,projectLifecycle,profile,revision,profileLifecycle,asset,gates,validation.ToArray());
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
    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,string kind,CreateEngineeringRecord r,CancellationToken ct)=>Create(actor,kind,r,null,ct);
    public Task<SavedIdentity> ImportResultAsync(SessionPrincipal actor,ImportResultManifest request,CancellationToken ct)
    {
        var manifest=ExternalResultRules.Parse(request,clock.GetUtcNow());
        return Create(actor,"validation",manifest.Record,manifest,ct);
    }
    public async Task<VirtualRehearsalReceipt> RunRehearsalAsync(SessionPrincipal actor,Guid projectId,RunVirtualRehearsal request,CancellationToken ct)
    {
        if(request.Version==Guid.Empty)throw new ArgumentException("Project version required.");
        var result=VirtualAuthorityRehearsal.Run(request.Scenario);
        var project=await FindAsync(actor.Scope,"project",projectId,ct)??throw new KeyNotFoundException();
        if(project.Version!=request.Version||project.Lifecycle=="retired")throw new RecordVersionConflictException();
        var now=clock.GetUtcNow();
        var evidence=new VirtualRehearsalEvidence(1,"virtual-authority-rehearsal","fixture",projectId,project.ProfileRevision,now,result);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(evidence,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if(bytes.Length>StoredEvidenceRules.MaxBytes)throw new InvalidOperationException("Fixture exceeds evidence limit.");
        var data=new EngineeringInput(request.Code,request.Name,"virtual-authority:"+result.Scenario,
            "Application-generated protocol fixture. No equipment connection or physical acceptance.","sil",null,null,result.Passed?"pass":"fail",
            StoredEvidenceRules.Digest(bytes),now,"fixture");
        var manifest=new ValidatedResultManifest(new(null,projectId,data),project.ProfileRevision,bytes,"virtual-authority-rehearsal.json");
        var saved=await Create(actor,"validation",manifest.Record,manifest,ct,request.Version);
        return new(saved.Id,saved.Version,result);
    }
    private Task<SavedIdentity> Create(SessionPrincipal actor,string kind,CreateEngineeringRecord r,ValidatedResultManifest? manifest,CancellationToken ct,Guid? projectVersion=null)
    {
        var data=EngineeringRules.Validate(kind,r.Data,clock.GetUtcNow());
        if(kind=="project"?(r.ProfileId is null||r.ProjectId is not null):(r.ProjectId is null||r.ProfileId is not null))throw new ArgumentException("Select an approved profile for a project, or an existing project for an engineering record.");
        var id=Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            var parent=kind=="project"?
              "SELECT NULL::uuid AS project_id,id AS profile_id,approved_revision AS profile_revision FROM equipment_profiles WHERE organization_id=@org AND workspace_id=@work AND id=@parent AND lifecycle='approved'":
              "SELECT e.id AS project_id,e.profile_id,e.profile_revision FROM engineering_records e JOIN equipment_profiles p ON (p.organization_id,p.workspace_id,p.id,p.approved_revision)=(e.organization_id,e.workspace_id,e.profile_id,e.profile_revision) WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@parent AND e.kind='project' AND e.lifecycle<>'retired' AND p.lifecycle='approved' AND (@project_version IS NULL OR e.version=@project_version)";
            await using var cmd=new NpgsqlCommand($"""
              INSERT INTO engineering_records(id,organization_id,workspace_id,kind,project_id,profile_id,profile_revision,code,name,reference,detail,category,quantity,unit,outcome,digest,occurred_at,evidence_source,lifecycle,created_by,created_at,updated_by,updated_at,version)
              SELECT @id,@org,@work,@kind,project_id,profile_id,profile_revision,@code,@name,@reference,@detail,@category,@quantity,@unit,@outcome,@digest,@occurred,@source,'draft',@actor,@now,@actor,@now,@next FROM ({parent}) parent
              WHERE (@expected_revision IS NULL OR profile_revision=@expected_revision)
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);BindData(cmd,data);cmd.Parameters.AddWithValue("kind",kind);cmd.Parameters.AddWithValue("parent",r.ProfileId??r.ProjectId!.Value);
            cmd.Parameters.AddWithValue("project_version",NpgsqlDbType.Uuid,(object?)projectVersion??DBNull.Value);
            cmd.Parameters.AddWithValue("expected_revision",NpgsqlDbType.Uuid,(object?)manifest?.ProfileRevision??DBNull.Value);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new KeyNotFoundException();
            if(manifest is not null)
            {
                await using var quota=new NpgsqlCommand("SELECT coalesce(sum(octet_length(payload)),0) FROM stored_evidence_artifacts WHERE organization_id=@org AND workspace_id=@work",c,tx);
                Scope(quota,actor.Scope);
                if(Convert.ToInt64(await quota.ExecuteScalarAsync(ct))+manifest.Bytes.Length>StoredEvidenceRules.WorkspaceQuotaBytes)
                    throw new ArgumentException("Workspace small-evidence storage limit reached.");
                await using var insert=new NpgsqlCommand("""
                  INSERT INTO stored_evidence_artifacts(record_id,organization_id,workspace_id,filename,digest,payload,attached_by,attached_at)
                  VALUES(@id,@org,@work,@file,@digest,@payload,@actor,@now)
                  """,c,tx);
                IdentityWrite.Bind(insert,actor,id,now,next);insert.Parameters.AddWithValue("file",manifest.FileName);
                insert.Parameters.AddWithValue("digest",data.Digest!);insert.Parameters.AddWithValue("payload",manifest.Bytes);
                await insert.ExecuteNonQueryAsync(ct);
                return projectVersion is null?"engineering-result.imported":"engineering-rehearsal.executed";
            }
            return "engineering-record.created";
        },ct);
    }
    public async Task<ReusedBomReceipt> ReuseBomAsync(SessionPrincipal actor,Guid targetId,ReuseReviewedBom r,CancellationToken ct)
    {
        if(targetId==Guid.Empty||r.SourceProjectId==Guid.Empty||targetId==r.SourceProjectId||r.Version==Guid.Empty)throw new ArgumentException("Distinct source and target projects and target version required.");
        var prefix=IdentityRules.Name(r.CodePrefix,48);var reference=IdentityRules.Name(r.CompatibilityReference,120);
        if(!prefix.All(ch=>char.IsAsciiLetterOrDigit(ch)||ch is '-' or '_' or '.'))throw new ArgumentException("Invalid BOM code prefix.");
        var copied=new List<Guid>();
        var saved=await writes.ExecuteAsync(actor,targetId,async(c,tx,now,next)=>{
            await using var guard=new NpgsqlCommand("""
              SELECT t.profile_id,t.profile_revision
              FROM engineering_records t JOIN engineering_records s ON (s.organization_id,s.workspace_id)=(t.organization_id,t.workspace_id)
              JOIN equipment_profiles tp ON (tp.organization_id,tp.workspace_id,tp.id,tp.approved_revision)=(t.organization_id,t.workspace_id,t.profile_id,t.profile_revision)
              JOIN equipment_profiles sp ON (sp.organization_id,sp.workspace_id,sp.id,sp.approved_revision)=(s.organization_id,s.workspace_id,s.profile_id,s.profile_revision)
              WHERE t.organization_id=@org AND t.workspace_id=@work AND t.id=@id AND t.kind='project' AND t.lifecycle='draft' AND t.version=@expected
              AND s.id=@source AND s.kind='project' AND s.lifecycle='reviewed' AND tp.lifecycle='approved' AND sp.lifecycle='approved'
              AND tp.manufacturer=sp.manufacturer AND tp.model=sp.model FOR UPDATE OF t
              """,c,tx);
            Scope(guard,actor.Scope);guard.Parameters.AddWithValue("id",targetId);guard.Parameters.AddWithValue("source",r.SourceProjectId);guard.Parameters.AddWithValue("expected",r.Version);
            Guid profile,revision;
            await using(var row=await guard.ExecuteReaderAsync(ct)){if(!await row.ReadAsync(ct))throw new ArgumentException("Select a reviewed source and draft target with approved profiles for the same manufacturer/model.");profile=row.GetGuid(0);revision=row.GetGuid(1);}
            await using var count=new NpgsqlCommand("""
              SELECT count(*) FROM (SELECT 1 FROM engineering_records WHERE organization_id=@org AND workspace_id=@work AND project_id=@source AND kind='bom' AND lifecycle='reviewed' LIMIT 101) q
              """,c,tx);
            Scope(count,actor.Scope);count.Parameters.AddWithValue("source",r.SourceProjectId);
            if(Convert.ToInt64(await count.ExecuteScalarAsync(ct)) is <1 or >100)throw new ArgumentException("Reuse requires 1–100 reviewed source BOM lines.");
            // Only specifications are copied. No serial inventory, approvals, inspection outcomes or validation evidence.
            await using var insert=new NpgsqlCommand("""
              INSERT INTO engineering_records(id,organization_id,workspace_id,kind,project_id,profile_id,profile_revision,code,name,reference,detail,quantity,unit,lifecycle,created_by,created_at,updated_by,updated_at,version,copied_from_id,copy_reference)
              SELECT gen_random_uuid(),@org,@work,'bom',@id,@profile,@revision,@prefix||'-'||lpad(row_number() OVER(ORDER BY code,id)::text,3,'0'),
                name,reference,detail,quantity,unit,'draft',@actor,@now,@actor,@now,gen_random_uuid(),id,@copy
              FROM engineering_records WHERE organization_id=@org AND workspace_id=@work AND project_id=@source AND kind='bom' AND lifecycle='reviewed' RETURNING id
              """,c,tx);
            IdentityWrite.Bind(insert,actor,targetId,now,next);
            insert.Parameters.AddWithValue("profile",profile);insert.Parameters.AddWithValue("revision",revision);insert.Parameters.AddWithValue("source",r.SourceProjectId);
            insert.Parameters.AddWithValue("prefix",prefix);insert.Parameters.AddWithValue("copy",reference);
            await using(var rows=await insert.ExecuteReaderAsync(ct)){while(await rows.ReadAsync(ct))copied.Add(rows.GetGuid(0));}
            foreach(var id in copied)await RecordEvent(c,tx,actor.Scope,actor.ActorId,id,"engineering-bom.reused",now,ct);
            await using var update=new NpgsqlCommand("UPDATE engineering_records SET version=@next,updated_at=@now,updated_by=@actor WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected",c,tx);
            IdentityWrite.Bind(update,actor,targetId,now,next);update.Parameters.AddWithValue("expected",r.Version);
            if(await update.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            return "engineering-project.bom-reused";
        },ct);
        return new(saved.Id,saved.Version,copied.Count);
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
            if(action=="edited"&&data?.Digest is not null)condition+=" AND (e.digest=@digest OR NOT EXISTS(SELECT 1 FROM stored_evidence_artifacts a WHERE a.record_id=e.id))";
            if(kind=="validation"&&action=="edited")condition+=" AND NOT EXISTS(SELECT 1 FROM stored_evidence_artifacts a WHERE a.record_id=e.id AND a.filename IN ('simulation-result.json','inspection-result.json','virtual-authority-rehearsal.json'))";
            var independentReview=kind=="checklist"&&action=="reviewed";
            if(independentReview)condition+=" AND (e.category IS NULL OR NOT(e.category=ANY(@independent)) OR (e.created_by<>@actor AND e.updated_by<>@actor))";
            if(kind=="validation"&&action=="reviewed")condition+=" AND e.evidence_source IS NOT NULL";
            await using var cmd=new NpgsqlCommand($"UPDATE engineering_records e SET {update},updated_by=@actor,updated_at=@now,version=@next WHERE e.organization_id=@org AND e.workspace_id=@work AND e.kind=@kind AND e.id=@id AND e.version=@expected AND {condition}",c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("kind",kind);cmd.Parameters.AddWithValue("expected",version);
            if(independentReview)cmd.Parameters.AddWithValue("independent",PilotEvidenceRequirements.IndependentReviewCategories.ToArray());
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
