using Robotics.Domain.Records;

namespace Robotics.Application.Integrations;

public sealed class CommercialSettings
{
    public bool Enabled {get;init;}
    public bool EnforceSimulationCapture {get;init;}
    public string? BaseUrl {get;init;}
    public bool AllowLoopbackFixture {get;init;}
    public string? FeatureCode {get;init;}
    public CommercialMapping[] Mappings {get;init;}=[];
    public const string ProductCode="axonforge";
    public Uri? Validate(bool development)
    {
        if(EnforceSimulationCapture&&!Enabled)throw new InvalidOperationException("Capture entitlement enforcement requires the commercial integration.");
        if(!Enabled)return null;
        if(!Uri.TryCreate(BaseUrl,UriKind.Absolute,out var uri)||
            !(uri.Scheme==Uri.UriSchemeHttps||development&&AllowLoopbackFixture&&uri.IsLoopback&&uri.Scheme==Uri.UriSchemeHttp)||
            uri.AbsolutePath!="/"||uri.UserInfo.Length!=0||uri.Query.Length!=0||uri.Fragment.Length!=0)
            throw new InvalidOperationException("Commercial integration requires a trusted HTTPS origin.");
        if(FeatureCode is null||FeatureCode.Length>120||!FeatureCode.StartsWith("axonforge.",StringComparison.Ordinal)||
            FeatureCode.Length<11||FeatureCode.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('.' or '-' or '_')))
            throw new InvalidOperationException("Configure an explicit AxonForge package feature.");
        if(Mappings.Length==0||Mappings.Any(m=>m.TenantId==Guid.Empty||m.OrganizationId==Guid.Empty||m.WorkspaceId==Guid.Empty||
            string.IsNullOrWhiteSpace(m.KeyFile)||!Path.IsPathFullyQualified(m.KeyFile))||
            Mappings.Select(m=>m.TenantId).Distinct().Count()!=Mappings.Length||
            Mappings.Select(m=>(m.OrganizationId,m.WorkspaceId)).Distinct().Count()!=Mappings.Length)
            throw new InvalidOperationException("Configure unique tenant/workspace mappings and absolute key file paths.");
        return uri;
    }
    public CommercialMapping? For(RecordScope scope)=>Enabled?Mappings.SingleOrDefault(m=>m.OrganizationId==scope.OrganizationId&&m.WorkspaceId==scope.WorkspaceId):null;
}
public sealed class CommercialMapping
{
    public Guid TenantId {get;init;}
    public Guid OrganizationId {get;init;}
    public Guid WorkspaceId {get;init;}
    public string KeyFile {get;init;}="";
}
public sealed record CommercialStatus(string State,string? FeatureCode,string? SubscriptionStatus,int? Ceiling,DateTimeOffset? VerifiedAt,DateTimeOffset? ExpiresAt);
public interface ICommercialStatus
{
    Task<CommercialStatus> ReadAsync(RecordScope scope,CancellationToken ct);
}


public enum CaptureEntitlement { Allowed, Denied, Unavailable }
public sealed class CommercialCapturePolicy(CommercialSettings settings,ICommercialStatus status,TimeProvider clock)
{
    public async Task<CaptureEntitlement> CheckAsync(RecordScope scope,CancellationToken ct)
    {
        if(!settings.EnforceSimulationCapture)return CaptureEntitlement.Allowed;
        if(settings.For(scope) is null)return CaptureEntitlement.Denied;
        var result=await status.ReadAsync(scope,ct);
        if(result.State is "inactive" or "not-entitled" or "unmapped")return CaptureEntitlement.Denied;
        if(result.State!="active"||result.FeatureCode!=settings.FeatureCode||
            result.ExpiresAt is not {} expiry||expiry<=clock.GetUtcNow()||result.VerifiedAt is null)
            return CaptureEntitlement.Unavailable;
        return CaptureEntitlement.Allowed;
    }
}
