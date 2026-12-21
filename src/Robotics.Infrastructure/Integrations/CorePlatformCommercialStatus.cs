using System.Net;
using System.Text;
using System.Text.Json;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Integrations;

// Read-only status adapter; the product key never leaves the trusted server origin.
public sealed class CorePlatformCommercialStatus(HttpClient client,CommercialSettings settings,TimeProvider clock,SeatSettings seats):ICommercialStatus
{
    private sealed record Lifecycle(Guid? TenantId,string? ProductCode,string? Status,string? SubscriptionStatus,bool? Active,DateTimeOffset? IssuedAt,DateTimeOffset? ExpiresAt,string? Revision);
    private sealed record Entitlement(Guid? TenantId,string? ProductCode,string? FeatureCode,bool? Enabled,int? Ceiling,DateTimeOffset? ExpiresAt);
    public Task<CommercialStatus> ReadAsync(RecordScope scope,CancellationToken ct) =>
        ReadFeatureAsync(scope, settings.FeatureCode, ct);

    public Task<CommercialStatus> ReadSeatStatusAsync(RecordScope scope,CancellationToken ct) =>
        ReadFeatureAsync(scope, seats.CorePlatformFeature, ct);

    private async Task<CommercialStatus> ReadFeatureAsync(RecordScope scope,string? featureCode,CancellationToken ct)
    {
        CommercialStatus Unavailable()=>new("unavailable",featureCode,null,null,null,null);
        if(!settings.Enabled)return new("disabled",null,null,null,null,null);
        if(!CommercialSettings.ValidFeatureCode(featureCode))return Unavailable();
        var mapping=settings.For(scope);
        if(mapping is null)return new("unmapped",featureCode,null,null,null,null);
        try
        {
            var key=await ReadKey(mapping.KeyFile,ct);
            if(key is null)return Unavailable();
            var tenant=mapping.TenantId.ToString("D");
            // Exact product-integration API: two tenant-key-bound GETs, no generic vendor proxy.
            var lifecycle=await Get<Lifecycle>("api/v1/product-integration/tenants/"+tenant+"/lifecycle",key,ct);
            var entitlement=await Get<Entitlement>("api/v1/product-integration/entitlements/"+tenant+"/"+Uri.EscapeDataString(featureCode!),key,ct);
            var now=clock.GetUtcNow();
            if(lifecycle is null||entitlement is null||
                lifecycle.TenantId!=mapping.TenantId||entitlement.TenantId!=mapping.TenantId||
                lifecycle.ProductCode!=settings.ProductCode||entitlement.ProductCode!=settings.ProductCode||
                entitlement.FeatureCode!=featureCode||lifecycle.Active is null||entitlement.Enabled is null||
                !Valid(lifecycle.Status)||!Valid(lifecycle.SubscriptionStatus)||!Valid(lifecycle.Revision)||
                lifecycle.IssuedAt is not {} issued||issued>now.AddSeconds(30)||issued<now.AddMinutes(-3)||
                lifecycle.ExpiresAt is not {} lifeEnd||entitlement.ExpiresAt is not {} featureEnd||
                lifeEnd<=now||featureEnd<=now||lifeEnd>now.AddMinutes(3)||featureEnd>now.AddMinutes(3)||
                entitlement.Ceiling is <0)return Unavailable();
            var end=lifeEnd<featureEnd?lifeEnd:featureEnd;
            var state=lifecycle.Active!=true?"inactive":entitlement.Enabled==true?"active":"not-entitled";
            return new(state,featureCode,lifecycle.SubscriptionStatus,entitlement.Ceiling,now,end);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or HttpRequestException or JsonException or NotSupportedException){return Unavailable();}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return Unavailable();}
    }
    private static bool Valid(string? s)=>s is {Length:>0 and <=128}&&!s.Any(char.IsControl);
    internal static async Task<string?> ReadKey(string path,CancellationToken ct)
    {
        await using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024,true);
        var bytes=new byte[1025];int n=0;
        while(n<bytes.Length){var read=await f.ReadAsync(bytes.AsMemory(n),ct);if(read==0)break;n+=read;}
        if(n==bytes.Length)return null;
        var key=Encoding.UTF8.GetString(bytes,0,n).Trim();
        return key.StartsWith("sk_",StringComparison.Ordinal)&&key.Length is >=20 and <=512&&
            key.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-')?key:null;
    }
    private async Task<T?> Get<T>(string path,string key,CancellationToken ct)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,path);
        request.Headers.Add("X-Product-Code",settings.ProductCode);
        request.Headers.Add("X-API-Key",key);
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseContentRead,ct);
        if(response.StatusCode!=HttpStatusCode.OK)return default;
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsByteArrayAsync(ct),CorePlatformJson.Options);
    }
}
