using Robotics.Application.Identity;
using System.Text.Json.Serialization;

namespace Robotics.Application.Operations;

public sealed class AuditExportSettings
{
    public string? SigningKeyFile { get; init; }
    public bool Enabled => !string.IsNullOrWhiteSpace(SigningKeyFile);
    public void Validate()
    {
        if (Enabled && !Path.IsPathFullyQualified(SigningKeyFile!))
            throw new InvalidOperationException("Audit export signing key must have an absolute path.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AuditExportRequest(string? From, string? To);
public sealed record AuditExportEnvelope(int SchemaVersion, string Algorithm, string KeyId, string Payload, string Signature);
public sealed record ExportedAuditEvent(string Source, Guid Id, Guid? ActorId, Guid? TargetId, string? TargetType,
    string Action, DateTimeOffset OccurredAt, Guid CorrelationId);
public sealed record AuditExportPayload(int SchemaVersion, Guid ExportId, Guid OrganizationId, Guid WorkspaceId,
    Guid ExportedBy, DateTimeOffset ExportedAt, DateOnly From, DateOnly To, IReadOnlyList<ExportedAuditEvent> Events);

public sealed class AuditExportUnavailableException : Exception;
public sealed class AuditExportLimitException : Exception;

public interface IAuditExport
{
    Task<AuditExportEnvelope> ExportAsync(SessionPrincipal actor, AuditExportRequest request, CancellationToken ct);
}

public sealed record ProviderStatus(string State, DateTimeOffset? VerifiedAt, DateTimeOffset? ExpiresAt);
public sealed record SimulationStatus(string State);
public sealed record UsageRecoveryStatus(string State, long? Pending, long? Accepted, long? Expired,
    long? MappingConflict, DateTimeOffset? LastAttemptAt, DateTimeOffset? LastAcceptedAt,
    DateTimeOffset? LastFailedPendingAt, string Attention);
public sealed record RetentionRecoveryStatus(DateTimeOffset? LastRunAt, string Attention);
public sealed record ProviderRecoveryStatus(DateTimeOffset CheckedAt, bool AuditExportEnabled,
    ProviderStatus CorePlatform, SimulationStatus Simvora, UsageRecoveryStatus Usage, RetentionRecoveryStatus Retention);
public interface IProviderRecovery
{
    Task<ProviderRecoveryStatus> ReadAsync(SessionPrincipal actor, CancellationToken ct);
}

public static class OperationsAccess
{
    public static void RequireHumanAdministrator(SessionPrincipal actor)
    {
        if (actor.IsService || actor.IsPartner || !actor.HasPermission(Permissions.IdentityManage) ||
            actor.ActorId == Guid.Empty || actor.Scope.OrganizationId == Guid.Empty || actor.Scope.WorkspaceId == Guid.Empty)
            throw new UnauthorizedAccessException();
    }
}
