using Robotics.Application.Assets;
using Robotics.Domain.Records;

namespace Robotics.Application.Integrations;

public sealed class SimvoraSettings
{
    public bool Enabled { get; init; }
    public string? BaseUrl { get; init; }
    public bool LaunchEnabled { get; init; }
    public bool ResultsEnabled { get; init; }
    public bool AllowLoopbackFixture { get; init; }
    public SimvoraMapping[] Mappings { get; init; } = [];

    public Uri? Validate(bool development)
    {
        if (!Enabled) return null;
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == Uri.UriSchemeHttps || development && AllowLoopbackFixture && uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
            throw new InvalidOperationException("Simvora BaseUrl must be a trusted HTTPS origin.");
        if (Mappings.Length == 0 || Mappings.Any(x => x.OrganizationId == Guid.Empty || x.WorkspaceId == Guid.Empty ||
            !CorePlatformSettings.ValidPublicId(x.ProviderWorkspaceId) || !Path.IsPathFullyQualified(x.TokenFile) ||
            ((LaunchEnabled || ResultsEnabled) && !CorePlatformSettings.ValidPublicId(x.ExternalOrganizationId)) ||
            (ResultsEnabled && (!Guid.TryParseExact(x.ProviderWorkspaceId, "D", out var id) ||
                id == Guid.Empty || id.ToString("D") != x.ProviderWorkspaceId))) ||
            Mappings.Select(x => (x.OrganizationId, x.WorkspaceId)).Distinct().Count() != Mappings.Length ||
            Mappings.Select(x => x.ProviderWorkspaceId).Distinct(StringComparer.Ordinal).Count() != Mappings.Length)
            throw new InvalidOperationException("Configure unique Simvora provider-to-workspace mappings and absolute token file paths.");
        return uri;
    }

    public SimvoraMapping? For(RecordScope scope) => Enabled ? Mappings.SingleOrDefault(
        m => m.OrganizationId == scope.OrganizationId && m.WorkspaceId == scope.WorkspaceId) : null;
}

public sealed class SimvoraMapping
{
    public Guid OrganizationId { get; init; }
    public Guid WorkspaceId { get; init; }
    public string ProviderWorkspaceId { get; init; } = "";
    public string? ExternalOrganizationId { get; init; }
    public string TokenFile { get; init; } = "";
}

public sealed record SimvoraStatus(string State, bool CatalogEnabled, bool LaunchEnabled = false, bool ResultExchangeEnabled = false)
{
    public string SourceKind => "external-simulation";
}
public sealed record SimvoraQuery(int Page, int PageSize, string? Search);
public sealed record SimvoraCatalogItem(string Id, string Kind, string SourceId, string Title,
    string Description, string[] DomainIds, string[] Tags)
{
    public string SourceKind => "external-simulation";
}
public sealed record SimvoraCatalogPage(SimvoraCatalogItem[] Items, int Page, int PageSize, long TotalCount, long? UnfilteredCount);
public sealed record SimvoraLaunchRequest(Guid SimulatorReferenceId);
public sealed record SimvoraLaunch(string LaunchUrl, DateTimeOffset ExpiresAt);
public interface ISimvoraCatalog
{
    Task<ValidatedResultManifest> ResultAsync(RecordScope scope, Guid actorId, SimvoraResultImport request, CancellationToken ct);
    Task<SimvoraLaunch> LaunchAsync(RecordScope scope, Guid actorId, Guid simulatorReferenceId, CancellationToken ct);
    Task<SimvoraStatus> CapabilitiesAsync(RecordScope scope, CancellationToken ct);
    Task<SimvoraCatalogPage> ReadAsync(RecordScope scope, SimvoraQuery query, CancellationToken ct);
}
public sealed class SimvoraUnavailableException : Exception;
public sealed class SimvoraProtocolException : Exception;
public sealed class SimvoraResultDeniedException : Exception;
public sealed class SimvoraLaunchDeniedException : Exception;
public sealed class SimvoraThrottledException(int retryAfterSeconds) : Exception
{
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
}
