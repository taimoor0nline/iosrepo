namespace Robotics.Application.Identity;

// Only the home account can manage directional links. A target's ordinary login grants no return path.
public sealed record WorkspaceAccessItem(Guid Id, string OrganizationName, string WorkspaceName, string Username,
    bool Current, bool Home);
public sealed record WorkspaceAccessList(bool CanLink, IReadOnlyList<WorkspaceAccessItem> Items);

public sealed record LinkWorkspaceRequest(string? CurrentPassword, string? Username, string? Password)
{
    public override string ToString() => nameof(LinkWorkspaceRequest);
}

public interface IWorkspaceAccess
{
    Task<WorkspaceAccessList> ListAsync(SessionPrincipal caller, CancellationToken ct = default);
    Task LinkAsync(SessionPrincipal caller, LinkWorkspaceRequest request, CancellationToken ct = default);
    Task UnlinkAsync(SessionPrincipal caller, Guid id, CancellationToken ct = default);
    Task<IssuedSession> SwitchAsync(SessionPrincipal caller, Guid id, CancellationToken ct = default);
}
