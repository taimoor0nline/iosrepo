using Npgsql;
using Robotics.Application.Edge;

namespace Robotics.Infrastructure.Edge;

// Hold a shared credential lock for the entire read/ingest transaction so rotation or
// revocation cannot race the credential check and subsequent operation.
internal static class DeviceAccess
{
    // The local collectors cannot distinguish two approved mappings for the same
    // protocol/signal. Exclude ambiguous legacy pairs as well as preventing new
    // ones during approval. Lock a copied mapping's target approval through ingest.
    internal const string EligibleMapping = """
        NOT EXISTS (
          SELECT 1 FROM observation_channels other
          WHERE (other.organization_id,other.workspace_id,other.gateway_id,other.protocol,other.source_ref)
            = (ch.organization_id,ch.workspace_id,ch.gateway_id,ch.protocol,ch.source_ref)
            AND other.lifecycle='approved' AND other.id<>ch.id
        )
        AND (ch.template_target_profile_id IS NULL OR EXISTS (
          SELECT 1 FROM equipment_profiles p
          WHERE (p.organization_id,p.workspace_id,p.asset_id,p.id,p.approved_revision)
            = (ch.organization_id,ch.workspace_id,ch.asset_id,ch.template_target_profile_id,ch.template_target_profile_revision)
            AND p.lifecycle='approved' FOR SHARE OF p
        ))
        """;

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
