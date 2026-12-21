using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Application.Workspaces;

public sealed class PlatformProvisioningPolicy(CommercialSettings settings, CorePlatformSettings core,
    ICommercialDirectory directory, ICommercialStatus status, TimeProvider clock)
{
    public bool Integrated => settings.Enabled || core.Enabled;

    public async Task<(RecordScope Scope, DateTimeOffset? ExpiresAt)> ResolveAsync(bool createOrganization,
        Guid? organizationId, Guid? workspaceId, CancellationToken ct)
    {
        if (!Integrated)
        {
            if (createOrganization && organizationId.HasValue || workspaceId.HasValue)
                throw new ArgumentException("Standalone installations assign new identifiers.");
            return (new RecordScope(organizationId ?? Guid.NewGuid(), Guid.NewGuid()), null);
        }

        if (organizationId is null || workspaceId is null)
            throw new ArgumentException("Specify the mapped organization and workspace identifiers.");
        var scope = new RecordScope(organizationId.Value, workspaceId.Value);
        if (settings.For(scope) is null || !settings.DirectoryEnabled || core.Enabled && !core.IsMapped(scope))
            throw new CommercialProvisioningException();
        var tenant = await directory.ReadAsync(scope, ct);
        if (tenant.State != "verified") throw new CommercialProvisioningException();
        var entitlement = await status.ReadAsync(scope, ct);
        if (entitlement.State != "active" || entitlement.FeatureCode != settings.FeatureCode ||
            entitlement.VerifiedAt is null || entitlement.ExpiresAt is not { } expires || expires <= clock.GetUtcNow())
            throw new CommercialProvisioningException();
        return (scope, expires);
    }
}
