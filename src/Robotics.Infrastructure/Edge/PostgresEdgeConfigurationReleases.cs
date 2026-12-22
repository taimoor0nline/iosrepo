using System.Data;
using System.Security.Cryptography;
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

public sealed class PostgresEdgeConfigurationReleases(NpgsqlDataSource source, RegistryDbContext db,
    EdgeConfigurationSigner signer, TimeProvider clock) : IEdgeConfigurationReleases
{
    private readonly IdentityWrite writes = new(source, clock);

    private static void Require(SessionPrincipal actor)
    {
        if(actor.IsPartner || actor.IsService || !actor.HasPermission(Permissions.IdentityManage))
            throw new UnauthorizedAccessException();
    }

    private IQueryable<EdgeReleaseEntry> Rows(RecordScope scope) => db.Database.SqlQueryRaw<EdgeReleaseEntry>("""
        SELECT r.id AS "Id",r.edge_id AS "EdgeId",e.code AS "GatewayCode",e.name AS "GatewayName",
          e.site_id AS "SiteId",r.generation AS "Generation",r.sequence AS "Sequence",
          r.lease_hours AS "LeaseHours",r.approval_reference AS "ApprovalReference",
          CASE WHEN EXISTS(SELECT 1 FROM edge_configuration_releases newer WHERE
            (newer.organization_id,newer.workspace_id,newer.edge_id)=(r.organization_id,r.workspace_id,r.edge_id)
              AND newer.sequence>r.sequence) THEN 'superseded'
            WHEN c.state IS DISTINCT FROM 'active' OR c.generation IS DISTINCT FROM r.generation THEN 'generation-ended'
            WHEN d.id IS NULL THEN 'pending'
            WHEN d.expires_at<=@now THEN 'expired'
            WHEN d.acknowledged_at IS NULL THEN 'awaiting-acknowledgement'
            ELSE 'acknowledged' END AS "Status",
          d.id AS "DeliveryId",d.payload_sha256 AS "PayloadSha256",d.issued_at AS "IssuedAt",
          d.expires_at AS "ExpiresAt",d.acknowledged_at AS "AcknowledgedAt",
          r.created_by AS "CreatedBy",r.created_at AS "CreatedAt",r.created_by AS "UpdatedBy",
          r.created_at AS "UpdatedAt",r.version AS "Version",r.restore_release_id AS "RestoreReleaseId"
        FROM edge_configuration_releases r
        JOIN edges e ON (e.organization_id,e.workspace_id,e.id)=(r.organization_id,r.workspace_id,r.edge_id)
        JOIN edge_credentials c ON (c.organization_id,c.workspace_id,c.edge_id)=(r.organization_id,r.workspace_id,r.edge_id)
        LEFT JOIN LATERAL (
            SELECT id,payload_sha256,issued_at,expires_at,acknowledged_at FROM edge_configuration_deliveries d
            WHERE (d.organization_id,d.workspace_id,d.release_id)=(r.organization_id,r.workspace_id,r.id)
            ORDER BY d.ordinal DESC LIMIT 1
        ) d ON TRUE
        WHERE r.organization_id=@org AND r.workspace_id=@work
        """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId),
        new NpgsqlParameter("now",clock.GetUtcNow()));

    public async Task<PageResult<EdgeReleaseEntry>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct)
    {
        Require(actor);
        var all=Rows(actor.Scope);var filtered=filters.EdgeReleases(all);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct);var count=await filtered.LongCountAsync(ct);
        var items=await filtered.Skip(filters.Query.Offset).Take(filters.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);return new(items,filters.Query.Page,filters.Query.PageSize,count,total);
    }

    public Task<EdgeReleaseEntry?> FindAsync(SessionPrincipal actor, Guid id, CancellationToken ct)
    {
        Require(actor);
        return Rows(actor.Scope).SingleOrDefaultAsync(x=>x.Id==id,ct);
    }

    public Task<EdgeReleaseEntry?> LatestAsync(SessionPrincipal actor, Guid edgeId, CancellationToken ct)
    {
        Require(actor);
        return Rows(actor.Scope).Where(x=>x.EdgeId==edgeId).OrderByDescending(x=>x.Sequence).FirstOrDefaultAsync(ct);
    }

    private record Release(Guid Id,int Generation,int Sequence,int LeaseHours);
    private record Delivery(Guid Id,int Ordinal,SignedEdgeConfiguration Envelope,string Digest,DateTimeOffset ExpiresAt,DateTimeOffset? AcknowledgedAt);
    private static async Task<Release?> Latest(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,Guid edgeId,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT id,generation,sequence,lease_hours FROM edge_configuration_releases
            WHERE organization_id=@org AND workspace_id=@work AND edge_id=@edge
            ORDER BY sequence DESC LIMIT 1
            """,c,tx);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("edge",edgeId);
        await using var r=await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)?new(r.GetGuid(0),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3)):null;
    }

    private static async Task<Delivery?> LastDelivery(NpgsqlConnection c,NpgsqlTransaction tx,RecordScope scope,Guid releaseId,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT id,ordinal,payload,signature,payload_sha256,expires_at,acknowledged_at
            FROM edge_configuration_deliveries WHERE organization_id=@org AND workspace_id=@work AND release_id=@release
            ORDER BY ordinal DESC LIMIT 1
            """,c,tx);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("release",releaseId);
        await using var r=await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)?new(r.GetGuid(0),r.GetInt32(1),new(r.GetString(2),r.GetString(3)),r.GetString(4),
            r.GetFieldValue<DateTimeOffset>(5),r.IsDBNull(6)?null:r.GetFieldValue<DateTimeOffset>(6)):null;
    }

    // The credential row serializes release issuance, generation changes, delivery renewal and acknowledgements.
    private static async Task<DeviceIdentity?> Device(NpgsqlConnection c,NpgsqlTransaction tx,byte[] digest,CancellationToken ct)
    {
        await using var cmd=new NpgsqlCommand("""
            SELECT c.edge_id,c.organization_id,c.workspace_id,e.site_id,c.generation
            FROM edge_credentials c JOIN edges e ON (e.organization_id,e.workspace_id,e.id)=(c.organization_id,c.workspace_id,c.edge_id)
            WHERE c.state='active' AND c.device_digest=@digest FOR UPDATE OF c
            """,c,tx);
        cmd.Parameters.AddWithValue("digest",digest);
        await using var r=await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)?new(r.GetGuid(0),r.GetGuid(1),r.GetGuid(2),r.GetGuid(3),r.GetInt32(4)):null;
    }

    public Task<SavedIdentity> IssueAsync(SessionPrincipal actor, IssueEdgeRelease request, CancellationToken ct)
    {
        Require(actor);
        if(request.EdgeId==Guid.Empty||request.ExpectedGatewayVersion==Guid.Empty||request.PreviousReleaseId==Guid.Empty||request.RestoreReleaseId==Guid.Empty||request.LeaseHours is not (1 or 6 or 24) ||
            string.IsNullOrEmpty(request.ApprovalReference)||request.ApprovalReference.Length>120||
            request.ApprovalReference.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('_' or '.' or ':' or '-')))
            throw new ArgumentException("A gateway, approved lease duration and bounded approval reference are required.");
        var id=Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>
        {
            await using var credential=new NpgsqlCommand("""
                SELECT c.generation,c.state,e.version FROM edge_credentials c
                JOIN edges e ON (e.organization_id,e.workspace_id,e.id)=(c.organization_id,c.workspace_id,c.edge_id)
                WHERE c.organization_id=@org AND c.workspace_id=@work AND c.edge_id=@edge FOR UPDATE OF c
                """,c,tx);
            Scope(credential,actor.Scope);credential.Parameters.AddWithValue("edge",request.EdgeId);
            int generation;
            await using(var r=await credential.ExecuteReaderAsync(ct))
            {
                if(!await r.ReadAsync(ct))throw new KeyNotFoundException();
                generation=r.GetInt32(0);
                if(r.GetString(1)!="active"||r.GetGuid(2)!=request.ExpectedGatewayVersion)throw new RecordVersionConflictException();
            }
            var prior=await Latest(c,tx,actor.Scope,request.EdgeId,ct);
            if(prior?.Id!=request.PreviousReleaseId||prior?.Sequence==int.MaxValue)throw new RecordVersionConflictException();
            if(request.RestoreReleaseId is { } restore)
            {
                // Restore only the approved lease setting from a previously acknowledged release in the
                // same enrollment generation. Never reuse an envelope, expiry or credentials.
                if(prior is null || prior.Generation!=generation || restore==prior.Id)
                    throw new RecordVersionConflictException();
                await using var historical=new NpgsqlCommand("""
                    SELECT r.lease_hours FROM edge_configuration_releases r
                    WHERE r.organization_id=@org AND r.workspace_id=@work AND r.edge_id=@edge
                      AND r.id=@restore AND r.generation=@generation AND r.sequence<@sequence
                      AND EXISTS(SELECT 1 FROM edge_configuration_deliveries d
                        WHERE (d.organization_id,d.workspace_id,d.release_id)=(r.organization_id,r.workspace_id,r.id)
                          AND d.acknowledged_at IS NOT NULL)
                    """,c,tx);
                Scope(historical,actor.Scope);historical.Parameters.AddWithValue("edge",request.EdgeId);
                historical.Parameters.AddWithValue("restore",restore);historical.Parameters.AddWithValue("generation",generation);
                historical.Parameters.AddWithValue("sequence",prior.Sequence);
                if(await historical.ExecuteScalarAsync(ct) is not int hours || hours!=request.LeaseHours)
                    throw new RecordVersionConflictException();
            }
            await using var insert=new NpgsqlCommand("""
                INSERT INTO edge_configuration_releases(id,organization_id,workspace_id,edge_id,generation,sequence,
                    lease_hours,approval_reference,created_by,created_at,version,restore_release_id)
                VALUES(@id,@org,@work,@edge,@generation,@sequence,@hours,@reference,@actor,@now,@next,@restore)
                """,c,tx);
            IdentityWrite.Bind(insert,actor,id,now,next);
            insert.Parameters.AddWithValue("edge",request.EdgeId);insert.Parameters.AddWithValue("generation",generation);
            insert.Parameters.AddWithValue("sequence",(prior?.Sequence??0)+1);
            insert.Parameters.AddWithValue("hours",request.LeaseHours);insert.Parameters.AddWithValue("reference",request.ApprovalReference);
            insert.Parameters.Add(new NpgsqlParameter("restore",NpgsqlTypes.NpgsqlDbType.Uuid){Value=(object?)request.RestoreReleaseId??DBNull.Value});
            await insert.ExecuteNonQueryAsync(ct);return request.RestoreReleaseId.HasValue
                ? "edge.configuration.release-restored" : "edge.configuration.release-issued";
        },ct);
    }

    public async Task<SignedEdgeConfiguration?> DownloadAsync(string? token,CancellationToken ct)
    {
        if(PostgresEdgeRegistry.Digest(token,"ad_") is not {} digest)return null;
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        var device=await Device(c,tx,digest,ct);
        if(device is null)return null;
        var scope=new RecordScope(device.OrganizationId,device.WorkspaceId);
        var release=await Latest(c,tx,scope,device.DeviceId,ct);
        if(release is null)
        {
            // Existing unmanaged gateways retain their original lease contract until explicitly managed.
            await tx.CommitAsync(ct);return signer.Sign(device);
        }
        if(release.Generation!=device.Generation)throw new RecordVersionConflictException();
        var previous=await LastDelivery(c,tx,scope,release.Id,ct);
        var now=clock.GetUtcNow();
        if(previous is not null&&previous.ExpiresAt>now.AddMinutes(5))
        {
            await tx.CommitAsync(ct);return previous.Envelope;
        }
        if(previous?.Ordinal==int.MaxValue)throw new RecordVersionConflictException();
        var envelope=signer.Sign(device,release.Id,release.Sequence,release.LeaseHours,now);
        var hash=Convert.ToHexStringLower(SHA256.HashData(Convert.FromBase64String(envelope.Payload)));
        var deliveryId=Guid.NewGuid();
        await using var insert=new NpgsqlCommand("""
            INSERT INTO edge_configuration_deliveries(id,organization_id,workspace_id,release_id,ordinal,payload,
                signature,payload_sha256,issued_at,expires_at)
            VALUES(@id,@org,@work,@release,@ordinal,@payload,@signature,@hash,@now,@expires)
            """,c,tx);
        Scope(insert,scope);insert.Parameters.AddWithValue("id",deliveryId);insert.Parameters.AddWithValue("release",release.Id);
        insert.Parameters.AddWithValue("ordinal",(previous?.Ordinal??0)+1);insert.Parameters.AddWithValue("payload",envelope.Payload);
        insert.Parameters.AddWithValue("signature",envelope.Signature);insert.Parameters.AddWithValue("hash",hash);
        insert.Parameters.AddWithValue("now",now);insert.Parameters.AddWithValue("expires",now.AddHours(release.LeaseHours));
        await insert.ExecuteNonQueryAsync(ct);
        await RecordEvent(c,tx,scope,device.DeviceId,deliveryId,"edge.configuration.downloaded",now,ct);
        await tx.CommitAsync(ct);return envelope;
    }

    public async Task<DeploymentAcknowledgementResult> AcknowledgeAsync(string? token,EdgeDeploymentAcknowledgement request,CancellationToken ct)
    {
        if(PostgresEdgeRegistry.Digest(token,"ad_") is not {} digest)return DeploymentAcknowledgementResult.Unauthorized;
        await using var c=await source.OpenConnectionAsync(ct);
        await using var tx=await c.BeginTransactionAsync(ct);
        var device=await Device(c,tx,digest,ct);
        if(device is null)return DeploymentAcknowledgementResult.Unauthorized;
        if(request.ReleaseId==Guid.Empty||request.ReleaseSequence<=0||request.PayloadSha256 is null||
            request.PayloadSha256.Length!=64||request.PayloadSha256.AsSpan().ContainsAnyExcept("0123456789abcdef"))
            throw new ArgumentException("A release ID, sequence and lowercase SHA-256 digest are required.");
        var scope=new RecordScope(device.OrganizationId,device.WorkspaceId);
        var release=await Latest(c,tx,scope,device.DeviceId,ct);
        if(release is null||release.Generation!=device.Generation||release.Id!=request.ReleaseId||
            release.Sequence!=request.ReleaseSequence)return DeploymentAcknowledgementResult.Conflict;
        var delivery=await LastDelivery(c,tx,scope,release.Id,ct);
        var now=clock.GetUtcNow();
        if(delivery is null||delivery.ExpiresAt<=now||delivery.Digest!=request.PayloadSha256)
            return DeploymentAcknowledgementResult.Conflict;
        if(delivery.AcknowledgedAt is null)
        {
            await using var update=new NpgsqlCommand("""
                UPDATE edge_configuration_deliveries SET acknowledged_at=@now
                WHERE organization_id=@org AND workspace_id=@work AND id=@id AND acknowledged_at IS NULL
                """,c,tx);
            Scope(update,scope);update.Parameters.AddWithValue("id",delivery.Id);update.Parameters.AddWithValue("now",now);
            if(await update.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            await RecordEvent(c,tx,scope,device.DeviceId,delivery.Id,"edge.configuration.acknowledged",now,ct);
        }
        await tx.CommitAsync(ct);return DeploymentAcknowledgementResult.Accepted;
    }
}
