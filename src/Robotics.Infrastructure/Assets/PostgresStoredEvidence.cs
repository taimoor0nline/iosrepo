using Npgsql;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Assets;
public sealed class PostgresStoredEvidence(NpgsqlDataSource source,TimeProvider clock):IStoredEvidence
{
    private readonly IdentityWrite writes=new(source,clock,Permissions.EngineeringManage);
    public async Task<EvidenceVerification> VerifyAsync(RecordScope scope,string kind,Guid id,CancellationToken ct)
    {
        StoredEvidenceRules.Kind(kind);
        await using var cmd=source.CreateCommand("""
          SELECT e.digest,a.filename,a.digest,a.payload,a.attached_by,a.attached_at
          FROM engineering_records e LEFT JOIN stored_evidence_artifacts a ON
            (e.organization_id,e.workspace_id,e.id)=(a.organization_id,a.workspace_id,a.record_id)
          WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@id AND e.kind=@kind
          """);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("id",id);cmd.Parameters.AddWithValue("kind",kind);
        await using var row=await cmd.ExecuteReaderAsync(ct);
        if(!await row.ReadAsync(ct))throw new KeyNotFoundException();
        var declared=row.GetString(0);
        if(row.IsDBNull(1))return new(id,"not-stored",null,null,declared,null,null,null);
        var bytes=row.GetFieldValue<byte[]>(3);var actual=StoredEvidenceRules.Digest(bytes);
        return new(id,actual==declared&&actual==row.GetString(2)?"verified":"mismatch",row.GetString(1),bytes.Length,declared,actual,row.GetGuid(4),row.GetFieldValue<DateTimeOffset>(5));
    }

    public async Task<EvidenceDownload> DownloadAsync(RecordScope scope,string kind,Guid id,CancellationToken ct)
    {
        StoredEvidenceRules.Kind(kind);
        await using var cmd=source.CreateCommand("""
          SELECT e.digest,a.filename,a.digest,a.payload FROM engineering_records e
          JOIN stored_evidence_artifacts a ON (e.organization_id,e.workspace_id,e.id)=(a.organization_id,a.workspace_id,a.record_id)
          WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@id AND e.kind=@kind
          """);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("id",id);cmd.Parameters.AddWithValue("kind",kind);
        await using var row=await cmd.ExecuteReaderAsync(ct);
        if(!await row.ReadAsync(ct))throw new KeyNotFoundException();
        var bytes=row.GetFieldValue<byte[]>(3);var digest=StoredEvidenceRules.Digest(bytes);
        if(digest!=row.GetString(0)||digest!=row.GetString(2))throw new RecordVersionConflictException();
        return new(row.GetString(1),digest,Convert.ToBase64String(bytes));
    }
    public Task<SavedIdentity> AttachAsync(SessionPrincipal actor,string kind,Guid id,AttachEvidence request,CancellationToken ct)
    {
        StoredEvidenceRules.Kind(kind);
        if(request.Version==Guid.Empty)throw new ArgumentException("Version required.");
        var bytes=StoredEvidenceRules.Decode(request.Base64);var digest=StoredEvidenceRules.Digest(bytes);
        var filename=StoredEvidenceRules.FileName(request.FileName);
        if(filename.ToLowerInvariant() is "simulation-result.json" or "inspection-result.json" or "virtual-authority-rehearsal.json" or "joint-calibration.json" or "bench-result.json" or "hil-result.json" or "site-result.json")throw new ArgumentException("Reserved result manifest filename; use the result import operation.");
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            await using var guard=new NpgsqlCommand("""
              SELECT 1 FROM engineering_records e
              WHERE e.organization_id=@org AND e.workspace_id=@work AND e.id=@id AND e.kind=@kind AND e.version=@expected
                AND e.lifecycle='draft' AND e.digest=@digest AND (e.kind<>'validation' OR e.evidence_source<>'not-executed')
                AND EXISTS(SELECT 1 FROM equipment_profiles p WHERE (p.organization_id,p.workspace_id,p.id,p.approved_revision)=(e.organization_id,e.workspace_id,e.profile_id,e.profile_revision) AND p.lifecycle='approved')
                AND EXISTS(SELECT 1 FROM engineering_records p WHERE (p.organization_id,p.workspace_id,p.id)=(e.organization_id,e.workspace_id,e.project_id) AND p.lifecycle<>'retired')
                AND NOT EXISTS(SELECT 1 FROM stored_evidence_artifacts a WHERE a.record_id=e.id)
              FOR UPDATE
              """,c,tx);
            IdentityWrite.Bind(guard,actor,id,now,next);guard.Parameters.AddWithValue("kind",kind);guard.Parameters.AddWithValue("expected",request.Version);guard.Parameters.AddWithValue("digest",digest);
            if(await guard.ExecuteScalarAsync(ct) is null)throw new RecordVersionConflictException();
            // IdentityWrite serializes privileged writes in the workspace, including quota accounting.
            await using var quota=new NpgsqlCommand("SELECT coalesce(sum(octet_length(payload)),0) FROM stored_evidence_artifacts WHERE organization_id=@org AND workspace_id=@work",c,tx);
            Scope(quota,actor.Scope);
            if(Convert.ToInt64(await quota.ExecuteScalarAsync(ct))+bytes.Length>StoredEvidenceRules.WorkspaceQuotaBytes)
                throw new ArgumentException("Workspace small-evidence storage limit reached.");
            await using var insert=new NpgsqlCommand("""
              INSERT INTO stored_evidence_artifacts(record_id,organization_id,workspace_id,filename,digest,payload,attached_by,attached_at)
              VALUES(@id,@org,@work,@file,@digest,@payload,@actor,@now);
              UPDATE engineering_records SET version=@next,updated_by=@actor,updated_at=@now
                WHERE organization_id=@org AND workspace_id=@work AND id=@id;
              """,c,tx);
            IdentityWrite.Bind(insert,actor,id,now,next);insert.Parameters.AddWithValue("file",filename);insert.Parameters.AddWithValue("digest",digest);insert.Parameters.AddWithValue("payload",bytes);
            await insert.ExecuteNonQueryAsync(ct);return "engineering-artifact.attached";
        },ct);
    }
}
