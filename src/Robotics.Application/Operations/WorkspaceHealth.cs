using Robotics.Application.Identity;

namespace Robotics.Application.Operations;

public sealed record WorkspaceHealthSummary(Guid WorkspaceId, DateTimeOffset CheckedAt, long RegisteredGateways,
    long PendingGateways, long ActiveGateways, long RevokedGateways, long RecentlySeenGateways,
    long StaleOrUnseenGateways, long RecentlyDegradedGateways, DateTimeOffset? LastSeenAt);

public interface IWorkspaceHealth
{
    Task<WorkspaceHealthSummary> ReadAsync(SessionPrincipal actor, CancellationToken ct);
}
