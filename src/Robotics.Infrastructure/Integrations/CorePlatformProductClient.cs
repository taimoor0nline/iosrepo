using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Integrations;

public sealed class CorePlatformProductClient(HttpClient client,CommercialSettings settings,TimeProvider clock):ICommercialDirectory
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){MaxDepth=8};
    private sealed record Entry(Guid Subject,string? DisplayName,bool? Active);
    private sealed record Snapshot(Guid TenantId,string? Provider,string? Revision,DateTimeOffset IssuedAt,Entry[]? Entries);
    private sealed record Receipt(Guid TenantId,string? ProductCode,Guid EventId,bool? Accepted,bool? Duplicate);
    public async Task<CommercialDirectoryStatus> ReadAsync(RecordScope scope,CancellationToken ct)
    {
        if(!settings.Enabled||!settings.DirectoryEnabled)return new("disabled",null,null,null,null);
        if(settings.For(scope) is not {} mapping)return new("unmapped",null,null,null,null);
        var data=await Request<Snapshot>(mapping,HttpMethod.Get,$"api/v1/product-integration/identity/{mapping.TenantId:D}/snapshot",null,ct);
        var now=clock.GetUtcNow();
        if(data is null||data.TenantId!=mapping.TenantId||data.Provider!="coreplatform-saas"||
            data.Revision is not {Length:64}||data.Revision.Any(c=>!char.IsAsciiDigit(c)&&c is not (>= 'a' and <= 'f'))||
            data.IssuedAt<now.AddMinutes(-2)||data.IssuedAt>now.AddSeconds(30)||
            data.Entries is not {Length:>=1 and <=100} entries||
            entries.Any(e=>e is null||e.Subject==Guid.Empty||e.Active is null||string.IsNullOrWhiteSpace(e.DisplayName))||
            entries.Select(e=>e.Subject).Distinct().Count()!=entries.Length)
            return new("unavailable",null,null,null,null);
        return new("verified",data.Revision,data.IssuedAt,entries.Count(e=>e.Active==true),entries.Count(e=>e.Active==false));
    }
    public async Task<bool> SubmitAsync(CommercialMapping mapping,Guid id,string metric,DateTimeOffset generated,CancellationToken ct)
    {
        var reply=await Request<Receipt>(mapping,HttpMethod.Post,$"api/v1/product-integration/tenants/{mapping.TenantId:D}/usage",
            new{eventId=id,metricCode=metric,quantity=1,occurredAt=generated},ct);
        return reply is not null&&reply.TenantId==mapping.TenantId&&reply.ProductCode==CommercialSettings.ProductCode&&
            reply.EventId==id&&reply.Accepted==true&&reply.Duplicate is not null;
    }
    private async Task<T?> Request<T>(CommercialMapping mapping,HttpMethod method,string path,object? body,CancellationToken ct)
    {
        try
        {
            var key=await CorePlatformCommercialStatus.ReadKey(mapping.KeyFile,ct);
            if(key is null)return default;
            using var request=new HttpRequestMessage(method,path);
            request.Headers.Add("X-Product-Code",CommercialSettings.ProductCode);
            request.Headers.Add("X-API-Key",key);
            if(body is not null)request.Content=JsonContent.Create(body);
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseContentRead,ct);
            if(response.StatusCode!=HttpStatusCode.OK)return default;
            return JsonSerializer.Deserialize<T>(await response.Content.ReadAsByteArrayAsync(ct),Json);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or HttpRequestException or JsonException or NotSupportedException){return default;}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return default;}
    }
}
