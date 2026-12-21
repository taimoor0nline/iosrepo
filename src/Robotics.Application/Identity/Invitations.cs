using Robotics.Application.Lists;

namespace Robotics.Application.Identity;

public sealed record CreateInvitation(string Username, string DisplayName, Guid RoleId);
public sealed record RevokeInvitation(Guid Version);
public sealed record AcceptInvitation(string Token, string Password)
{
    public override string ToString() => nameof(AcceptInvitation);
}

public sealed record IssuedInvitation(Guid Id, Guid Version, string Token, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(IssuedInvitation);
}

public sealed record InvitationEntry(Guid Id, Guid Version, string Username, string DisplayName, Guid RoleId,
    string RoleName, string Status, DateTimeOffset ExpiresAt, Guid CreatedBy, DateTimeOffset CreatedAt,
    Guid UpdatedBy, DateTimeOffset UpdatedAt) : IDirectoryEntry;

public sealed record InvitationRole(Guid Id, string Name);

public sealed record InvitationOptions(IReadOnlyList<InvitationRole> Items, int Page, int PageSize, long TotalCount,
    long UnfilteredCount, long Used, int? Limit, string Source);

public interface IWorkspaceInvitations
{
    Task<PageResult<InvitationEntry>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct);
    Task<InvitationOptions> OptionsAsync(SessionPrincipal actor, ListQuery query, CancellationToken ct);
    Task<IssuedInvitation> IssueAsync(SessionPrincipal actor, CreateInvitation request, CancellationToken ct);
    Task RevokeAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct);
    Task AcceptAsync(AcceptInvitation request, CancellationToken ct);
}

public static class InvitationRules
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(48);

    public static void RequireManager(SessionPrincipal actor)
    {
        if (actor.IsService || actor.IsPartner || !actor.HasPermission(Permissions.InvitationManage))
            throw new UnauthorizedAccessException();
    }

    // Delegates can issue operational roles only. Only administrators may appoint another inviter.
    public static string[] Delegable(IReadOnlyList<string> grants)
    {
        var administrator = grants.Contains(Permissions.IdentityManage);
        return grants.Where(p => administrator || p != Permissions.InvitationManage).ToArray();
    }
}

public sealed partial record DirectoryFilters
{
    public IOrderedQueryable<InvitationEntry> Invitations(IQueryable<InvitationEntry> scoped)
    {
        var rows = Audit(scoped);
        if (Status is not null)
        {
            if (Status is not ("pending" or "accepted" or "expired" or "revoked"))
                throw new ArgumentException("Invalid invitation status.", nameof(Status));
            rows = rows.Where(x => x.Status == Status);
        }
        if (Query.Search?.ToLowerInvariant() is { } search)
            rows = rows.Where(x => x.Username.ToLower().Contains(search) ||
                x.DisplayName.ToLower().Contains(search) || x.RoleName.ToLower().Contains(search));
        return SortBy switch
        {
            null or "username" => Sort(rows, x => x.Username),
            "displayName" => Sort(rows, x => x.DisplayName),
            "roleName" => Sort(rows, x => x.RoleName),
            "status" => Sort(rows, x => x.Status),
            "expiresAt" => Sort(rows, x => x.ExpiresAt),
            _ => SortAudit(rows)
        };
    }
}
