using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Infrastructure.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Integrations;

// RFC 7662 at the configured confidential-client endpoint. The provider must explicitly
// issue user-delegated access tokens for AxonForge's audience and exchange scope.
public sealed class IntrospectedFederatedIdentity(HttpClient client,NpgsqlDataSource source,FederatedIdentitySettings settings,TimeProvider clock):IFederatedIdentity
{
    public async Task<IssuedSession?> ExchangeAsync(string? accessToken,CancellationToken ct)
    {
        if(!settings.Enabled||accessToken is not {Length:>=16 and <=8192}||accessToken.Any(c=>c<'!'||c>'~'))return null;
        FederatedAccountMapping mapping;DateTimeOffset externalExpiry;
        try
        {
            var secret=await ReadSecret(ct);
            if(secret is null)return null;
            using var request=new HttpRequestMessage(HttpMethod.Post,settings.IntrospectionUrl);
            request.Headers.Authorization=new AuthenticationHeaderValue("Basic",Convert.ToBase64String(Encoding.UTF8.GetBytes(
                Uri.EscapeDataString(settings.IntrospectionClientId!)+":"+Uri.EscapeDataString(secret))));
            request.Content=new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["token"]=accessToken,["token_type_hint"]="access_token"
            });
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseContentRead,ct);
            if(response.StatusCode!=System.Net.HttpStatusCode.OK)return null;
            using var body=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct),new JsonDocumentOptions{MaxDepth=8,AllowDuplicateProperties=false});
            var json=body.RootElement;
            if(json.ValueKind!=JsonValueKind.Object||
                !json.TryGetProperty("active",out var active)||active.ValueKind!=JsonValueKind.True||
                Claim(json,"iss")!=settings.Issuer||Claim(json,"client_id")!=settings.LoginClientId||
                !string.Equals(Claim(json,"token_type"),"Bearer",StringComparison.OrdinalIgnoreCase)||
                !AudienceMatches(json)||!(Claim(json,"scope")??"").Split(' ',StringSplitOptions.RemoveEmptyEntries).Contains(settings.RequiredScope!,StringComparer.Ordinal)||
                Claim(json,"sub") is not {} subject||settings.Find(subject) is not {} linked||
                !Number(json,"exp",out var exp))return null;
            mapping=linked;
            externalExpiry=DateTimeOffset.FromUnixTimeSeconds(exp);
            var now=clock.GetUtcNow();
            if(externalExpiry<=now||externalExpiry>now.AddMinutes(30)||
                json.TryGetProperty("nbf",out _)&&(!Number(json,"nbf",out var nbf)||DateTimeOffset.FromUnixTimeSeconds(nbf)>now)||
                json.TryGetProperty("iat",out _)&&(!Number(json,"iat",out var iat)||DateTimeOffset.FromUnixTimeSeconds(iat)>now.AddSeconds(30)))return null;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or HttpRequestException or JsonException or ArgumentException or InvalidOperationException){return null;}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return null;}

        var scope=mapping.Scope;
        await using var connection=await source.OpenConnectionAsync(ct);
        await using var tx=await connection.BeginTransactionAsync(ct);
        var verified=clock.GetUtcNow();
        var expires=externalExpiry<verified.AddMinutes(5)?externalExpiry:verified.AddMinutes(5);
        if(expires<=verified)return null;
        await using var account=new NpgsqlCommand("""
            SELECT 1 FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
            JOIN identity_roles r ON (r.organization_id,r.workspace_id,r.id)=(a.organization_id,a.workspace_id,a.role_id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@actor AND a.enabled AND a.deleted_at IS NULL
              AND p.kind=0 AND NOT (@manage=ANY(r.permissions))
              AND NOT EXISTS(SELECT 1 FROM partner_accounts pa WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=(a.organization_id,a.workspace_id,a.id))
            FOR UPDATE OF a,r
            """,connection,tx);
        Scope(account,scope);account.Parameters.AddWithValue("actor",mapping.AccountId);account.Parameters.AddWithValue("manage",Permissions.IdentityManage);
        if(await account.ExecuteScalarAsync(ct) is null)return null;

        // Independent of local session lifetime: a submitted external token is redeemable once until its actual expiry.
        await using var prune=new NpgsqlCommand("DELETE FROM federated_redemptions WHERE expires_at<=@now",connection,tx);
        prune.Parameters.AddWithValue("now",verified);await prune.ExecuteNonQueryAsync(ct);
        await using var redeem=new NpgsqlCommand("""
            INSERT INTO federated_redemptions(token_hash,expires_at) VALUES(@hash,@expires) ON CONFLICT DO NOTHING
            """,connection,tx);
        redeem.Parameters.AddWithValue("hash",SHA256.HashData(Encoding.UTF8.GetBytes(accessToken)));
        redeem.Parameters.AddWithValue("expires",externalExpiry);
        if(await redeem.ExecuteNonQueryAsync(ct)!=1)return null;
        var (token,digest)=CredentialProtection.NewToken();
        var id=Guid.NewGuid();
        await using var issue=new NpgsqlCommand("""
            INSERT INTO identity_sessions(id,organization_id,workspace_id,account_id,token_hash,issued_at,expires_at,federated)
              VALUES(@id,@org,@work,@actor,@hash,@now,@expires,true)
            """,connection,tx);
        Scope(issue,scope);issue.Parameters.AddWithValue("id",id);issue.Parameters.AddWithValue("actor",mapping.AccountId);
        issue.Parameters.AddWithValue("hash",digest);issue.Parameters.AddWithValue("now",verified);issue.Parameters.AddWithValue("expires",expires);
        await issue.ExecuteNonQueryAsync(ct);
        await RecordEvent(connection,tx,scope,mapping.AccountId,id,"login.federated",verified,ct);
        await tx.CommitAsync(ct);
        return new(token,expires);
    }
    private static string? Claim(JsonElement json,string key)=>json.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
    private static bool Number(JsonElement json,string key,out long value)
    {
        value=0;return json.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt64(out value);
    }
    private bool AudienceMatches(JsonElement json)
    {
        if(!json.TryGetProperty("aud",out var audience))return false;
        return audience.ValueKind==JsonValueKind.String?audience.GetString()==settings.Audience:
            audience.ValueKind==JsonValueKind.Array&&audience.GetArrayLength()==1&&
            audience[0].ValueKind==JsonValueKind.String&&audience[0].GetString()==settings.Audience;
    }
    private async Task<string?> ReadSecret(CancellationToken ct)
    {
        await using var file=new FileStream(settings.SecretFile!,FileMode.Open,FileAccess.Read,FileShare.Read,1024,true);
        var buffer=new byte[1025];
        int count=0;
        while(count<buffer.Length){var n=await file.ReadAsync(buffer.AsMemory(count),ct);if(n==0)break;count+=n;}
        if(count==buffer.Length)return null;
        var secret=Encoding.UTF8.GetString(buffer,0,count).Trim();
        return secret is {Length:>=16 and <=1024}&&!secret.Any(char.IsControl)?secret:null;
    }
}
