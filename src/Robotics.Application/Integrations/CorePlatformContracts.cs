using Robotics.Application.Identity;
using Robotics.Domain.Records;

namespace Robotics.Application.Integrations;

public sealed class CorePlatformSettings
{
    public bool Enabled { get; init; }
    public string? BaseUrl { get; init; }
    public bool AllowLoopbackFixture { get; init; }
    public CorePlatformMapping[] Mappings { get; init; } = [];

    public Uri? Validate(bool development)
    {
        if (!Enabled) return null;
        if (!Uri.TryCreate(BaseUrl,UriKind.Absolute,out var uri) ||
            !(uri.Scheme==Uri.UriSchemeHttps || development && AllowLoopbackFixture && uri.IsLoopback && uri.Scheme==Uri.UriSchemeHttp) ||
            uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0 || uri.AbsolutePath!="/")
            throw new InvalidOperationException("CorePlatform BaseUrl must be a trusted HTTPS origin.");
        if (Mappings.Length==0 || Mappings.Any(x=>!ValidPublicId(x.TenantPublicId)||x.OrganizationId==Guid.Empty||x.WorkspaceId==Guid.Empty) ||
            Mappings.Select(x=>x.TenantPublicId).Distinct(StringComparer.Ordinal).Count()!=Mappings.Length ||
            Mappings.Select(x=>(x.OrganizationId,x.WorkspaceId)).Distinct().Count()!=Mappings.Length)
            throw new InvalidOperationException("Configure unique CorePlatform tenant-to-workspace mappings.");
        return uri;
    }

    public static bool ValidPublicId(string? id) => id is {Length:>0 and <=128} &&
        id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.');

    public bool IsMapped(RecordScope scope,string? tenant=null)=>Enabled && Mappings.Any(x=>
        x.OrganizationId==scope.OrganizationId && x.WorkspaceId==scope.WorkspaceId &&
        (tenant is null || string.Equals(x.TenantPublicId,tenant,StringComparison.Ordinal)));

    public RecordScope? ScopeFor(string tenant)
    {
        var item=Enabled?Mappings.SingleOrDefault(x=>string.Equals(x.TenantPublicId,tenant,StringComparison.Ordinal)):null;
        return item is null?null:new RecordScope(item.OrganizationId,item.WorkspaceId);
    }
}

public sealed class CorePlatformMapping
{
    public string TenantPublicId { get; init; } = "";
    public Guid OrganizationId { get; init; }
    public Guid WorkspaceId { get; init; }
}

public interface ICorePlatformIdentity
{
    Task<SessionPrincipal?> AuthenticateAsync(string key,CancellationToken ct);
}
