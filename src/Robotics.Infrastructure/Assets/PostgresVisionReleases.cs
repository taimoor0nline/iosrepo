using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Assets;

public sealed class PostgresVisionReleases(NpgsqlDataSource source, RegistryDbContext db, TimeProvider clock) : IVisionReleases
{
    private readonly IdentityWrite writes = new(source, clock, Permissions.EngineeringManage);
    private static void Require(SessionPrincipal actor)
    {
        if(actor.IsPartner || actor.IsService || !actor.HasPermission(Permissions.EngineeringManage)
            || !actor.HasPermission(Permissions.RegistryRead)) throw new UnauthorizedAccessException();
    }

    private IQueryable<VisionReleaseEntry> Rows(RecordScope scope) => db.Database.SqlQueryRaw<VisionReleaseEntry>("""
        SELECT v.id AS "Id",v.project_id AS "ProjectId",v.profile_revision AS "ProfileRevision",p.code AS "ProjectCode",
            v.revision AS "Revision",v.release_reference AS "ReleaseReference",v.model_id AS "ModelId",v.model_version AS "ModelVersion",
            v.camera_id AS "CameraId",v.valid_until AS "ValidUntil",v.manifest_sha256 AS "ManifestSha256",v.status AS "Status",
            v.approved_by AS "ApprovedBy",v.approved_at AS "ApprovedAt",v.approval_reference AS "ApprovalReference",
            v.decision_reference AS "DecisionReference",v.created_by AS "CreatedBy",v.created_at AS "CreatedAt",
            v.updated_by AS "UpdatedBy",v.updated_at AS "UpdatedAt",v.version AS "Version"
        FROM vision_releases v JOIN engineering_records p
            ON (p.organization_id,p.workspace_id,p.id)=(v.organization_id,v.workspace_id,v.project_id)
        WHERE v.organization_id=@org AND v.workspace_id=@work
        """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));

    public async Task<PageResult<VisionReleaseEntry>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct)
    {
        Require(actor);
        var all=Rows(actor.Scope); var filtered=filters.Vision(all);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct); var count=await filtered.LongCountAsync(ct);
        var items=await filtered.Skip(filters.Query.Offset).Take(filters.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(items,filters.Query.Page,filters.Query.PageSize,count,total);
    }

    private static async Task<VisionReleaseDetail?> Read(NpgsqlConnection c,NpgsqlTransaction tx,SessionPrincipal actor,Guid id,
        DateTimeOffset now,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT v.id,v.project_id,v.profile_revision,p.code,v.revision,v.release_reference,v.model_id,v.model_version,
                v.camera_id,v.valid_until,v.manifest_sha256,v.status,v.approved_by,v.approved_at,v.approval_reference,
                v.decision_reference,v.created_by,v.created_at,v.updated_by,v.updated_at,v.version,v.manifest
            FROM vision_releases v JOIN engineering_records p ON (p.organization_id,p.workspace_id,p.id)=(v.organization_id,v.workspace_id,v.project_id)
            WHERE v.organization_id=@org AND v.workspace_id=@work AND v.id=@id
            """,c,tx);
        Scope(cmd,actor.Scope);cmd.Parameters.AddWithValue("id",id);
        await using var r=await cmd.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct))return null;
        var row=new VisionReleaseEntry(r.GetGuid(0),r.GetGuid(1),r.GetGuid(2),r.GetString(3),r.GetInt32(4),r.GetString(5),
            r.GetString(6),r.GetString(7),r.GetString(8),r.GetFieldValue<DateTimeOffset>(9),r.GetString(10),r.GetString(11),
            r.IsDBNull(12)?null:r.GetGuid(12),r.IsDBNull(13)?null:r.GetFieldValue<DateTimeOffset>(13),r.IsDBNull(14)?null:r.GetString(14),
            r.GetString(15),r.GetGuid(16),r.GetFieldValue<DateTimeOffset>(17),r.GetGuid(18),r.GetFieldValue<DateTimeOffset>(19),r.GetGuid(20));
        return new(row,r.GetString(21),VisionReleaseRules.Actions(row,actor.ActorId,now));
    }

    public async Task<VisionReleaseDetail?> FindAsync(SessionPrincipal actor, Guid id, CancellationToken ct)
    {
        Require(actor);
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var result=await Read(c,tx,actor,id,clock.GetUtcNow(),ct);
        await tx.CommitAsync(ct);return result;
    }

    private static async Task RequireProject(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,
        Guid project,Guid revision,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT e.profile_revision,p.approved_revision,p.lifecycle,a.status,e.lifecycle
            FROM engineering_records e JOIN equipment_profiles p ON (p.organization_id,p.workspace_id,p.id)=(e.organization_id,e.workspace_id,e.profile_id)
            JOIN assets a ON (a.organization_id,a.workspace_id,a.id)=(p.organization_id,p.workspace_id,p.asset_id)
            WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@project AND e.kind='project'
            """,c,tx);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("project",project);
        await using var r=await cmd.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct))throw new KeyNotFoundException();
        if(r.GetGuid(0)!=revision || r.IsDBNull(1) || r.GetGuid(1)!=revision || r.GetString(2)!="approved" ||
            r.GetInt32(3)==(int)Robotics.Domain.Assets.AssetStatus.Inactive || r.GetString(4)=="retired")
            throw new RecordVersionConflictException();
    }

    public Task<SavedIdentity> SaveAsync(SessionPrincipal actor,Guid? id, SaveVisionRelease request,CancellationToken ct)
    {
        Require(actor);
        if(id.HasValue != request.Version.HasValue)throw new ArgumentException("An existing draft requires its version.");
        var releaseId=id??Guid.NewGuid();
        return writes.ExecuteAsync(actor,releaseId,async(c,tx,now,next)=>
        {
            var manifest=VisionReleaseRules.Parse(request.Manifest,now);
            if(id.HasValue)
            {
                var prior=await Read(c,tx,actor,releaseId,now,ct)??throw new KeyNotFoundException();
                IdentityWrite.RequireCurrent(request.Version!.Value,prior.Release.Version);
                if(!prior.AllowedActions.Contains("edit",StringComparer.Ordinal) ||
                    (prior.Release.ProjectId,prior.Release.ProfileRevision,prior.Release.Revision,prior.Release.ReleaseReference,prior.Release.CameraId)
                    !=(manifest.ProjectId,manifest.ProfileRevision,manifest.Revision,manifest.ReleaseReference,manifest.CameraId))
                    throw new RecordVersionConflictException();
            }
            await RequireProject(c,tx,actor.Scope,manifest.ProjectId,manifest.ProfileRevision,ct);
            await using var cmd=new NpgsqlCommand(id.HasValue?"""
                UPDATE vision_releases SET model_id=@model,model_version=@modelVersion,valid_until=@until,manifest=@manifest,
                  manifest_sha256=@digest,updated_by=@actor,updated_at=@now,version=@next
                WHERE organization_id=@org AND workspace_id=@work AND id=@id
                """:"""
                INSERT INTO vision_releases(id,organization_id,workspace_id,project_id,profile_revision,revision,release_reference,
                    model_id,model_version,camera_id,valid_until,manifest,manifest_sha256,status,decision_reference,
                    created_by,created_at,updated_by,updated_at,version)
                VALUES(@id,@org,@work,@project,@profile,@revision,@reference,@model,@modelVersion,@camera,@until,@manifest,@digest,
                    'draft',@reference,@actor,@now,@actor,@now,@next)
                """,c,tx);
            IdentityWrite.Bind(cmd,actor,releaseId,now,next);
            cmd.Parameters.AddWithValue("project",manifest.ProjectId);cmd.Parameters.AddWithValue("profile",manifest.ProfileRevision);
            cmd.Parameters.AddWithValue("revision",manifest.Revision);cmd.Parameters.AddWithValue("reference",manifest.ReleaseReference);
            cmd.Parameters.AddWithValue("model",manifest.ModelId);cmd.Parameters.AddWithValue("modelVersion",manifest.ModelVersion);
            cmd.Parameters.AddWithValue("camera",manifest.CameraId);cmd.Parameters.AddWithValue("until",manifest.ValidUntil);
            cmd.Parameters.AddWithValue("digest",manifest.Sha256);cmd.Parameters.AddWithValue("manifest",request.Manifest);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            return id.HasValue?"vision-release.edited":"vision-release.created";
        },ct);
    }

    public Task<SavedIdentity> TransitionAsync(SessionPrincipal actor,Guid id,VisionTransition request,CancellationToken ct)
    {
        Require(actor);
        var reference=VisionReleaseRules.Reference(request.Reference);
        if(request.Action is not ("submit" or "approve" or "activate" or "rollback" or "revoke"))
            throw new ArgumentException("Invalid release action.");
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            var detail=await Read(c,tx,actor,id,now,ct)??throw new KeyNotFoundException();
            var prior=detail.Release;
            IdentityWrite.RequireCurrent(request.Version,prior.Version);
            if(!detail.AllowedActions.Contains(request.Action,StringComparer.Ordinal))throw new RecordVersionConflictException();
            if(request.Action!="revoke")
            {
                var manifest=VisionReleaseRules.Parse(detail.Manifest,now);
                if(manifest.Sha256!=prior.ManifestSha256)throw new RecordVersionConflictException();
                await RequireProject(c,tx,actor.Scope,prior.ProjectId,prior.ProfileRevision,ct);
            }
            if(request.Action is "activate" or "rollback")
            {
                // The workspace write lock serializes the active-pointer switch and both audit events.
                await using var query=new NpgsqlCommand("""
                    SELECT id,revision FROM vision_releases
                    WHERE organization_id=@org AND workspace_id=@work AND project_id=@project AND camera_id=@camera AND status='active'
                    """,c,tx);
                Scope(query,actor.Scope);query.Parameters.AddWithValue("project",prior.ProjectId);query.Parameters.AddWithValue("camera",prior.CameraId);
                Guid? active=null;int revision=0;
                await using(var r=await query.ExecuteReaderAsync(ct))
                    if(await r.ReadAsync(ct)){active=r.GetGuid(0);revision=r.GetInt32(1);}
                if(active.HasValue)
                {
                    if(request.Action=="activate" && prior.Revision<=revision)throw new RecordVersionConflictException();
                    if(request.Action=="rollback" && prior.Revision>=revision)throw new RecordVersionConflictException();
                    await using var close=new NpgsqlCommand("""
                        UPDATE vision_releases SET status='superseded',decision_reference=@reference,updated_by=@actor,updated_at=@now,version=@next
                        WHERE organization_id=@org AND workspace_id=@work AND id=@id
                        """,c,tx);
                    IdentityWrite.Bind(close,actor,active.Value,now,Guid.NewGuid());close.Parameters.AddWithValue("reference",reference);
                    if(await close.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
                    await RecordEvent(c,tx,actor.Scope,actor.ActorId,active,"vision-release.superseded",now,ct);
                }
            }
            var status=request.Action switch{"submit"=>"submitted","approve"=>"approved","activate" or "rollback"=>"active",_=>"revoked"};
            var sql="""
                UPDATE vision_releases SET status=@status,decision_reference=@reference,updated_by=@actor,updated_at=@now,version=@next
                """ + (request.Action=="approve"?",approved_by=@actor,approved_at=@now,approval_reference=@reference":"") +
                " WHERE organization_id=@org AND workspace_id=@work AND id=@id";
            await using var cmd=new NpgsqlCommand(sql,c,tx);IdentityWrite.Bind(cmd,actor,id,now,next);
            cmd.Parameters.AddWithValue("status",status);cmd.Parameters.AddWithValue("reference",reference);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            return "vision-release."+request.Action;
        },ct);
    }

    public async Task<ActiveVisionSelection> SelectionAsync(SessionPrincipal actor,Guid id,CancellationToken ct)
    {
        Require(actor);
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var now=clock.GetUtcNow();
        var detail=await Read(c,tx,actor,id,now,ct)??throw new KeyNotFoundException();
        if(detail.Release.Status!="active" || detail.Release.ValidUntil<=now)throw new RecordVersionConflictException();
        var parsed=VisionReleaseRules.Parse(detail.Manifest,now);
        if(parsed.Sha256!=detail.Release.ManifestSha256)throw new RecordVersionConflictException();
        await RequireProject(c,tx,actor.Scope,detail.Release.ProjectId,detail.Release.ProfileRevision,ct);
        await tx.CommitAsync(ct);
        return new(id,detail.Manifest,detail.Release.ManifestSha256);
    }
}
