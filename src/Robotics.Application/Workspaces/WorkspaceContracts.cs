using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Workspaces;

public enum WorkspaceResource { Teams, Customers, Sites, Locations, Partners, TeamMembers, PartnerAccounts, PartnerSites, CoreBindings, SiteAssets }

public sealed record WorkspaceContext(Guid OrganizationId, string OrganizationName, Guid WorkspaceId, string WorkspaceName, Guid Version, bool CorePlatformMapped = false);
public sealed record RenameWorkspace(string Name, Guid Version);
public sealed record WorkspaceEntry(Guid Id, string Code, string Name, Guid? ParentId, string? ParentName,
    Guid? AccountId, Guid? SiteId, Guid CreatedBy, DateTimeOffset CreatedAt, Guid UpdatedBy, DateTimeOffset UpdatedAt,
    Guid Version, Guid[]? AssetIds = null) : IDirectoryEntry;
public sealed record WorkspaceInput(string? Code, string? Name, Guid? ParentId, Guid? AccountId, Guid? SiteId, Guid? Version, string? TenantPublicId = null, string? KeyPublicId = null,
    bool? InternalAccount = null, bool? RestrictAssets = null, Guid[]? AssetIds = null);

public interface IWorkspaceCatalog
{
    Task<WorkspaceContext?> ContextAsync(RecordScope scope, CancellationToken ct);
    Task<SavedIdentity> RenameAsync(SessionPrincipal principal, RenameWorkspace request, CancellationToken ct);
    Task<PageResult<WorkspaceEntry>> ListAsync(RecordScope scope, WorkspaceResource resource, DirectoryFilters filters, CancellationToken ct, Guid? locationSite=null);
    Task<WorkspaceEntry?> FindAsync(RecordScope scope, WorkspaceResource resource, Guid id, CancellationToken ct);
    Task<SavedIdentity> CreateAsync(SessionPrincipal principal, WorkspaceResource resource, WorkspaceInput input, CancellationToken ct);
    Task<SavedIdentity> UpdateAsync(SessionPrincipal principal, WorkspaceResource resource, Guid id, WorkspaceInput input, CancellationToken ct);
    Task DeleteAsync(SessionPrincipal principal, WorkspaceResource resource, Guid id, Guid version, CancellationToken ct);
}

public interface IWorkspaceProvisioning
{
    Task ProvisionAsync(RecordScope scope, string organizationName, string workspaceName, string username,
        string displayName, string password, CancellationToken ct = default);
}
