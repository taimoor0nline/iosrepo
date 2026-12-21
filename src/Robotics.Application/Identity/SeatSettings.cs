using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Application.Identity;

public sealed class SeatSettings
{
    public int? DefaultLimit { get; init; }
    public SeatMapping[] Mappings { get; init; } = [];
    public string? CorePlatformFeature { get; init; }

    public SeatSettings Validated(CommercialSettings commercial)
    {
        if (DefaultLimit is < 1 || Mappings.Any(x => x.OrganizationId == Guid.Empty ||
                x.WorkspaceId == Guid.Empty || x.Limit < 1) ||
            Mappings.Select(x => (x.OrganizationId, x.WorkspaceId)).Distinct().Count() != Mappings.Length)
            throw new InvalidOperationException("Configure positive workspace seat limits and unique organization/workspace pairs.");
        if (CorePlatformFeature is not null && (!commercial.Enabled ||
            !CommercialSettings.ValidFeatureCode(CorePlatformFeature) || CorePlatformFeature == commercial.FeatureCode))
            throw new InvalidOperationException("Configure a dedicated seat entitlement and enable CorePlatform.");
        return this;
    }

    public int? LocalLimit(RecordScope scope) => Mappings.SingleOrDefault(x =>
        x.OrganizationId == scope.OrganizationId && x.WorkspaceId == scope.WorkspaceId)?.Limit ?? DefaultLimit;
}

public sealed class SeatMapping
{
    public Guid OrganizationId { get; init; }
    public Guid WorkspaceId { get; init; }
    public int Limit { get; init; }
}

public sealed class SeatLimitException : Exception;
public sealed class SeatUnavailableException : Exception;
