using Robotics.Application.Identity;
using Robotics.Application.Lists;

namespace Robotics.Application.Edge;

public sealed record EdgeReleaseEntry(Guid Id, Guid EdgeId, string GatewayCode, string GatewayName,
    Guid SiteId, int Generation, int Sequence, int LeaseHours, string ApprovalReference, string Status,
    Guid? DeliveryId, string? PayloadSha256, DateTimeOffset? IssuedAt, DateTimeOffset? ExpiresAt,
    DateTimeOffset? AcknowledgedAt, Guid CreatedBy, DateTimeOffset CreatedAt, Guid UpdatedBy,
    DateTimeOffset UpdatedAt, Guid Version, Guid? RestoreReleaseId) : IDirectoryEntry;

public sealed record IssueEdgeRelease(Guid EdgeId, Guid ExpectedGatewayVersion, Guid? PreviousReleaseId, int LeaseHours, string ApprovalReference, Guid? RestoreReleaseId = null);
public sealed record EdgeDeploymentAcknowledgement(Guid ReleaseId, int ReleaseSequence, string PayloadSha256);

public enum DeploymentAcknowledgementResult { Accepted, Unauthorized, Conflict }

public interface IEdgeConfigurationReleases
{
    Task<PageResult<EdgeReleaseEntry>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct);
    Task<EdgeReleaseEntry?> FindAsync(SessionPrincipal actor, Guid id, CancellationToken ct);
    Task<EdgeReleaseEntry?> LatestAsync(SessionPrincipal actor, Guid edgeId, CancellationToken ct);
    Task<SavedIdentity> IssueAsync(SessionPrincipal actor, IssueEdgeRelease request, CancellationToken ct);
    Task<SignedEdgeConfiguration?> DownloadAsync(string? token, CancellationToken ct);
    Task<DeploymentAcknowledgementResult> AcknowledgeAsync(string? token, EdgeDeploymentAcknowledgement request, CancellationToken ct);
}
