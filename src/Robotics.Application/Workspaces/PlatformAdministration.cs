using System.Text.Json.Serialization;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Workspaces;

public sealed class PlatformAdministrator
{
    public Guid OrganizationId { get; init; }
    public Guid WorkspaceId { get; init; }
    public Guid ActorId { get; init; }
    public string CredentialStamp { get; init; } = "";
}

public sealed class PlatformAdministrationSettings
{
    public PlatformAdministrator[] Administrators { get; init; } = [];

    public void Validate()
    {
        if (Administrators.Any(a => a.OrganizationId == Guid.Empty || a.WorkspaceId == Guid.Empty || a.ActorId == Guid.Empty ||
                a.CredentialStamp is not { Length: 64 } || !a.CredentialStamp.All(char.IsAsciiHexDigitLower)) ||
            Administrators.DistinctBy(a => (a.OrganizationId, a.WorkspaceId, a.ActorId)).Count() != Administrators.Length)
            throw new InvalidOperationException("Each platform administrator requires a unique organization, workspace and actor with a credential stamp.");
    }

    public PlatformAdministrator? Grant(SessionPrincipal principal) =>
        principal.IsPartner || principal.IsService || !principal.HasPermission(Permissions.IdentityManage) ? null :
        Administrators.SingleOrDefault(a => a.OrganizationId == principal.Scope.OrganizationId &&
            a.WorkspaceId == principal.Scope.WorkspaceId && a.ActorId == principal.ActorId);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateOrganization(string OrganizationName, string WorkspaceName, string Username,
    string DisplayName, string Password, Guid? OrganizationId = null, Guid? WorkspaceId = null)
{
    public override string ToString() => nameof(CreateOrganization);
    public CreateWorkspace InitialWorkspace() => new(WorkspaceName, Username, DisplayName, Password, WorkspaceId);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateWorkspace(string WorkspaceName, string Username, string DisplayName,
    string Password, Guid? WorkspaceId = null)
{
    public override string ToString() => nameof(CreateWorkspace);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RenameOrganization(string Name, Guid Version);

public sealed record PlatformWorkspace(Guid Id, Guid OrganizationId, string OrganizationName, Guid OrganizationVersion,
    string WorkspaceName, Guid Version, Guid CreatedBy, DateTimeOffset CreatedAt, Guid UpdatedBy,
    DateTimeOffset UpdatedAt) : IDirectoryEntry;

public sealed class CommercialProvisioningException : Exception;
public sealed class CatalogExportLimitException : Exception;
public sealed record CatalogWorkspace(Guid Id, Guid OrganizationId, string Name, Guid Version,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, long EnabledAccounts, long ActiveGateways);
public sealed record OrganizationCatalogExport(int SchemaVersion, Guid OrganizationId, string Name, Guid Version,
    DateTimeOffset ExportedAt, IReadOnlyList<CatalogWorkspace> Workspaces);

public interface IPlatformAdministration
{
    Task<OrganizationCatalogExport> ExportAsync(SessionPrincipal actor, Guid organizationId, CancellationToken ct);
    Task<bool> CanManageAsync(SessionPrincipal actor, CancellationToken ct);
    Task<PageResult<PlatformWorkspace>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, Guid? organizationId, CancellationToken ct);
    Task<RecordScope> CreateAsync(SessionPrincipal actor, CreateOrganization request, CancellationToken ct);
    Task<RecordScope> AddAsync(SessionPrincipal actor, Guid organizationId, CreateWorkspace request, CancellationToken ct);
    Task<SavedIdentity> RenameAsync(SessionPrincipal actor, Guid organizationId, RenameOrganization request, CancellationToken ct);
}
