using System.Text.Json.Serialization;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Edge;

public sealed class EdgeSettings
{
    public bool Enabled { get; init; }
    public string? SigningKeyPath { get; init; }
}

public sealed record EdgeEntry(Guid Id, string Code, string Name, Guid SiteId, string SiteName,
    string Lifecycle, string Connection, DateTimeOffset? LastSeenAt, DateTimeOffset? SampledAt,
    string? Quality, string? DeviceStatus, Guid CreatedBy, DateTimeOffset CreatedAt,
    Guid UpdatedBy, DateTimeOffset UpdatedAt, Guid Version) : IDirectoryEntry;

public sealed record CreateEdge(string Code, string Name, Guid SiteId);
public sealed record EditEdge(string Name, Guid Version);
public sealed record EdgeVersion(Guid Version);
public sealed record EdgeEnrollment(Guid Id, Guid Version, string EnrollmentCode, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(EdgeEnrollment);
}
public sealed record DeviceIdentity(Guid DeviceId, Guid OrganizationId, Guid WorkspaceId, Guid SiteId, int Generation);
public sealed record EnrolledDevice(Guid DeviceId, Guid OrganizationId, Guid WorkspaceId, Guid SiteId,
    int Generation, string DeviceToken)
{
    public override string ToString() => nameof(EnrolledDevice);
}
public sealed record EdgeConfiguration(int SchemaVersion, Guid DeviceId, Guid OrganizationId, Guid WorkspaceId,
    Guid SiteId, int Generation, string Mode, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, int PollSeconds,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] Guid? ReleaseId = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int? ReleaseSequence = null);
public sealed record SignedEdgeConfiguration(string Payload, string Signature);
public sealed record EdgeHeartbeat(long Sequence, DateTimeOffset SampledAt, string Quality, string Status);
public enum HeartbeatResult { Accepted, Unauthorized, Conflict }
public interface IEdgeRegistry
{
    Task<PageResult<EdgeEntry>> ListAsync(RecordScope scope, DirectoryFilters filters, CancellationToken ct);
    Task<EdgeEntry?> FindAsync(RecordScope scope, Guid id, CancellationToken ct);
    Task<EdgeEnrollment> CreateAsync(SessionPrincipal principal, CreateEdge request, CancellationToken ct);
    Task<SavedIdentity> RenameAsync(SessionPrincipal principal, Guid id, EditEdge request, CancellationToken ct);
    Task<EdgeEnrollment> RenewAsync(SessionPrincipal principal, Guid id, EdgeVersion request, CancellationToken ct);
    Task<SavedIdentity> RevokeAsync(SessionPrincipal principal, Guid id, EdgeVersion request, CancellationToken ct);
    Task<EnrolledDevice?> EnrollAsync(string? code, CancellationToken ct);
    Task<DeviceIdentity?> AuthenticateAsync(string? token, CancellationToken ct);
    Task<HeartbeatResult> HeartbeatAsync(string? token, EdgeHeartbeat heartbeat, CancellationToken ct);
}
