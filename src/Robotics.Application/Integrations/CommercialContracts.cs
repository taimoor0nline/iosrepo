using Robotics.Domain.Records;

namespace Robotics.Application.Integrations;

public sealed class CommercialSettings
{
    public bool Enabled {get;init;}
    public bool EnforceSimulationCapture {get;init;}
    public bool DirectoryEnabled {get;init;}
    public bool UsageDeliveryEnabled {get;init;}
    public bool ScheduledUsageDeliveryEnabled {get;init;}
    public const int MaxScheduledWorkspacesPerCycle=6;
    public const int MaxScheduledParallelism=3;
    public int ScheduledUsageWorkspacesPerCycle {get;init;}=1;
    public int ScheduledUsageParallelism {get;init;}=1;
    public string? UsageMetricCode {get;init;}
    public DateTimeOffset? UsageStartUtc {get;init;}
    public string? BaseUrl {get;init;}
    public bool AllowLoopbackFixture {get;init;}
    public string? FeatureCode {get;init;}
    public CommercialMapping[] Mappings {get;init;}=[];
    // CorePlatform pins one product per host and compares the header ordinally.
    public string ProductCode {get;init;}="AXONFORGE";
    public Uri? Validate(bool development)
    {
        if(ScheduledUsageWorkspacesPerCycle is <1 or >MaxScheduledWorkspacesPerCycle ||
            ScheduledUsageParallelism is <1 or >MaxScheduledParallelism ||
            ScheduledUsageParallelism>ScheduledUsageWorkspacesPerCycle)
            throw new InvalidOperationException("Scheduled usage delivery requires bounded workspace batches and parallelism.");
        if(ScheduledUsageDeliveryEnabled&&!UsageDeliveryEnabled)throw new InvalidOperationException("Scheduled usage delivery requires explicit usage delivery configuration.");
        if((EnforceSimulationCapture||DirectoryEnabled||UsageDeliveryEnabled)&&!Enabled)throw new InvalidOperationException("Commercial features require the commercial integration.");
        if(Mappings.Any(m=>m.UsageReadTokenFile is {} path &&
            (!UsageDeliveryEnabled||!Path.IsPathFullyQualified(path)||path==m.KeyFile)))
            throw new InvalidOperationException("Usage readback requires delivery and a separate absolute tenant access token file.");
        if(ProductCode is not ("AXONFORGE" or "axonforge"))
            throw new InvalidOperationException("Commercial product code must be AXONFORGE or the explicit legacy axonforge code.");
        if(!Enabled)return null;
        if(!Uri.TryCreate(BaseUrl,UriKind.Absolute,out var uri)||
            !(uri.Scheme==Uri.UriSchemeHttps||development&&AllowLoopbackFixture&&uri.IsLoopback&&uri.Scheme==Uri.UriSchemeHttp)||
            uri.AbsolutePath!="/"||uri.UserInfo.Length!=0||uri.Query.Length!=0||uri.Fragment.Length!=0)
            throw new InvalidOperationException("Commercial integration requires a trusted HTTPS origin.");
        if(!ValidFeatureCode(FeatureCode))
            throw new InvalidOperationException("Configure an explicit AxonForge package feature.");
        if(UsageDeliveryEnabled&&(UsageStartUtc is not {} cutoff||cutoff.Offset!=TimeSpan.Zero||
            UsageMetricCode is not {Length:>=11 and <=100} metric||!metric.StartsWith("axonforge.",StringComparison.Ordinal)||
            metric.Any(c=>!char.IsAsciiLetterLower(c)&&!char.IsAsciiDigit(c)&&c is not ('.' or '-' or '_'))))
            throw new InvalidOperationException("Configure an explicit AxonForge usage metric and UTC start date.");
        if(Mappings.Length==0||Mappings.Any(m=>m.TenantId==Guid.Empty||m.OrganizationId==Guid.Empty||m.WorkspaceId==Guid.Empty||
            string.IsNullOrWhiteSpace(m.KeyFile)||!Path.IsPathFullyQualified(m.KeyFile))||
            Mappings.Select(m=>m.TenantId).Distinct().Count()!=Mappings.Length||
            Mappings.Select(m=>(m.OrganizationId,m.WorkspaceId)).Distinct().Count()!=Mappings.Length)
            throw new InvalidOperationException("Configure unique tenant/workspace mappings and absolute key file paths.");
        return uri;
    }
    public static bool ValidFeatureCode(string? code) =>
        code is { Length: >= 11 and <= 120 } && code.StartsWith("axonforge.", StringComparison.Ordinal) &&
        code.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    public CommercialMapping? For(RecordScope scope)=>Enabled?Mappings.SingleOrDefault(m=>m.OrganizationId==scope.OrganizationId&&m.WorkspaceId==scope.WorkspaceId):null;
}
public sealed class CommercialMapping
{
    public Guid TenantId {get;init;}
    public Guid OrganizationId {get;init;}
    public Guid WorkspaceId {get;init;}
    public string KeyFile {get;init;}="";
    public string? UsageReadTokenFile {get;init;}
}
public sealed record CommercialStatus(string State,string? FeatureCode,string? SubscriptionStatus,int? Ceiling,DateTimeOffset? VerifiedAt,DateTimeOffset? ExpiresAt);
public interface ICommercialStatus
{
    Task<CommercialStatus> ReadAsync(RecordScope scope,CancellationToken ct);
    Task<CommercialStatus> ReadSeatStatusAsync(RecordScope scope, CancellationToken ct) =>
        Task.FromResult(new CommercialStatus("unavailable", null, null, null, null, null));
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
