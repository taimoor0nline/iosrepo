using Npgsql;
using Robotics.Application.Edge;

namespace Robotics.Infrastructure.Edge;

// Hold a shared credential lock for the entire read/ingest transaction so rotation or
// revocation cannot race the credential check and subsequent operation.
internal static class DeviceAccess
{
    internal static async Task<DeviceIdentity?> AuthenticateAsync(NpgsqlConnection c,NpgsqlTransaction tx,string? token,CancellationToken ct)
    {
        if(PostgresEdgeRegistry.Digest(token,"ad_") is not { } digest) return null;
        await using var cmd=new NpgsqlCommand("""
            SELECT cred.edge_id,cred.organization_id,cred.workspace_id,e.site_id,cred.generation
            FROM edge_credentials cred JOIN edges e ON (e.organization_id,e.workspace_id,e.id)=(cred.organization_id,cred.workspace_id,cred.edge_id)
            WHERE cred.state='active' AND cred.device_digest=@digest FOR SHARE OF cred
            """,c,tx);
        cmd.Parameters.AddWithValue("digest",digest);
        await using var read=await cmd.ExecuteReaderAsync(ct);
        return await read.ReadAsync(ct)?new(read.GetGuid(0),read.GetGuid(1),read.GetGuid(2),read.GetGuid(3),read.GetInt32(4)):null;
    }
    internal static void Bind(NpgsqlCommand cmd,DeviceIdentity id)
    {
        cmd.Parameters.AddWithValue("org",id.OrganizationId); cmd.Parameters.AddWithValue("work",id.WorkspaceId);
        cmd.Parameters.AddWithValue("gateway",id.DeviceId); cmd.Parameters.AddWithValue("site",id.SiteId);
    }
}
