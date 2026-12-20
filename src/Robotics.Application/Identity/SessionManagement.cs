using Robotics.Application.Lists;

namespace Robotics.Application.Identity;

public enum SessionSort { IssuedAt, ExpiresAt }

public sealed record ActiveSession(Guid Id, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, bool IsCurrent);

public interface ISessionManagement
{
    Task<PageResult<ActiveSession>> ListAsync(SessionPrincipal caller, Guid? userId, ListQuery query,
        SessionSort sort, CancellationToken ct = default);
    Task RevokeAsync(SessionPrincipal caller, Guid sessionId, CancellationToken ct = default);
    Task RevokeAllAsync(SessionPrincipal caller, Guid userId, CancellationToken ct = default);
}

public static class SessionAccess
{
    public static bool MayManageOthers(SessionPrincipal caller)
    {
        if (caller.IsService) throw new UnauthorizedAccessException();
        return caller.HasPermission(Permissions.IdentityManage);
    }

    public static Guid ResolveUser(SessionPrincipal caller, Guid? userId)
    {
        if (!MayManageOthers(caller) && userId.HasValue && userId != caller.ActorId)
            throw new UnauthorizedAccessException();
        if (userId == Guid.Empty) throw new ArgumentException("Invalid user identifier.", nameof(userId));
        return userId ?? caller.ActorId;
    }
}
