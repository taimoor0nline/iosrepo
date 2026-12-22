using Robotics.Application.Identity;
using System.Text.Json.Serialization;

namespace Robotics.Application.Operations;

public sealed class OperationalAlertSettings
{
    public bool Enabled { get; init; }
    public int IntervalMinutes { get; init; } = 5;
    public int EscalationMinutes { get; init; } = 30;
    public void Validate()
    {
        if (IntervalMinutes is < 1 or > 60 || EscalationMinutes < IntervalMinutes || EscalationMinutes > 1440)
            throw new InvalidOperationException("Operational alert interval must be 1–60 minutes and escalation between the interval and 1440 minutes.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OperationalAlertRequest([property: JsonRequired] bool Enabled, Guid? Version);
public sealed record OperationalAlertLane(string Category, string Evidence, Guid? IncidentId,
    DateTimeOffset? OpenedAt, DateTimeOffset? ClosedAt, Guid? InitialEmailId, Guid? EscalationEmailId);
public sealed record OperationalAlertStatus(bool WorkerEnabled, bool EmailEnabled, int IntervalMinutes,
    int EscalationMinutes, bool Enabled, Guid? RecipientId, bool RecipientAvailable, Guid? Version,
    DateTimeOffset? CheckedAt, DateTimeOffset? NextCheckAt, Guid? UpdatedBy, DateTimeOffset? UpdatedAt,
    IReadOnlyList<OperationalAlertLane> Lanes);
public sealed class OperationalAlertUnavailableException : Exception;
public sealed class OperationalAlertRecipientUnavailableException : ArgumentException;
public interface IOperationalAlerts
{
    Task<OperationalAlertStatus> ReadAsync(SessionPrincipal actor, CancellationToken ct);
    Task<OperationalAlertStatus> ConfigureAsync(SessionPrincipal actor, OperationalAlertRequest request, CancellationToken ct);
}

// Only explicit evidence opens or resolves a lane. Disabled integration is not a claim of recovery.
public static class OperationalAlertEvidence
{
    public static IReadOnlyList<(string Category, string Evidence, bool Attention)> Evaluate(ProviderRecoveryStatus status) =>
    [
        ("coreplatform", status.CorePlatform.State, status.CorePlatform.State is not ("active" or "disabled")),
        ("simvora", status.Simvora.State, status.Simvora.State is not ("available" or "disabled")),
        ("usage", status.Usage.Attention, status.Usage.Attention is not ("none" or "disabled" or "pending")),
        ("retention", status.Retention.Attention, status.Retention.Attention is not ("none" or "disabled"))
    ];
}
