using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Integrations;

public sealed class CorePlatformIdentity(HttpClient client,NpgsqlDataSource source,CorePlatformSettings settings,TimeProvider clock) : ICorePlatformIdentity
{
    private const string IntrospectionScope="service_identity.introspect";
    private const string ReadScope="axonforge.registry.read";
    // Introspection returns CorePlatform's API envelope, unlike its product endpoints.
    private sealed record IntrospectionResponse(bool Success,Verification? Data,JsonElement? Error);
    private sealed record Verification(bool Authenticated,string? TenantPublicId,string? KeyPublicId,string[]? Scopes,DateTimeOffset? ExpiresAtUtc);

    public async Task<SessionPrincipal?> AuthenticateAsync(string key,CancellationToken ct)
    {
        if (!settings.Enabled || key.Length is <20 or >512 || !key.StartsWith("sk_",StringComparison.Ordinal) ||
            key.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('_' or '-'))) return null;
        Verification? verified;
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,"api/v1/service-identity/introspect");
            request.Headers.Add("X-API-Key",key);
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseContentRead,ct);
            if(response.StatusCode!=System.Net.HttpStatusCode.OK) return null;
            var result=await response.Content.ReadFromJsonAsync<IntrospectionResponse>(CorePlatformJson.Options,ct);
            if(result is not {Success:true,Error:null}) return null;
            verified=result.Data;
        }
        catch(HttpRequestException){return null;}
        catch(JsonException){return null;}
        catch(NotSupportedException){return null;}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return null;}
        if(verified is null || !verified.Authenticated ||
            !CorePlatformSettings.ValidPublicId(verified.TenantPublicId) || !CorePlatformSettings.ValidPublicId(verified.KeyPublicId) ||
            verified.Scopes is null || !verified.Scopes.Contains(IntrospectionScope,StringComparer.Ordinal) ||
            !verified.Scopes.Contains(ReadScope,StringComparer.Ordinal) ||
            verified.ExpiresAtUtc is { } expiry && expiry<=clock.GetUtcNow() ||
            settings.ScopeFor(verified.TenantPublicId!) is not { } scope) return null;

        // Local authority is independent of SaaS scopes; the binding refers to a specific active service account.
        await using var connection=await source.OpenConnectionAsync(ct);
        await using var cmd=new NpgsqlCommand("""
            SELECT a.id,p.display_name FROM core_bindings b
            JOIN identity_accounts a ON (a.organization_id,a.workspace_id,a.id)=(b.organization_id,b.workspace_id,b.account_id)
            JOIN actors p ON (p.organization_id,p.workspace_id,p.id)=(a.organization_id,a.workspace_id,a.id)
            JOIN identity_roles r ON (r.organization_id,r.workspace_id,r.id)=(a.organization_id,a.workspace_id,a.role_id)
            WHERE b.organization_id=@org AND b.workspace_id=@work AND b.tenant_public_id=@tenant AND b.key_public_id=@key
                AND a.enabled AND a.deleted_at IS NULL AND p.kind=1 AND @read=ANY(r.permissions)
            """,connection);
        Scope(cmd,scope);
        cmd.Parameters.AddWithValue("tenant",verified.TenantPublicId!);
        cmd.Parameters.AddWithValue("key",verified.KeyPublicId!);
        cmd.Parameters.AddWithValue("read",Permissions.RegistryRead);
        await using var row=await cmd.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct)?new SessionPrincipal(row.GetGuid(0),Guid.Empty,scope,row.GetString(1),[Permissions.RegistryRead],true):null;
    }
}
