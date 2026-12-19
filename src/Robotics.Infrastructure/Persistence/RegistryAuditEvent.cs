using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Persistence;

public sealed class RegistryAuditEvent
{
    private RegistryAuditEvent() { }

    internal RegistryAuditEvent(AuditedRecord record, string action, Guid correlationId)
    {
        Id = Guid.NewGuid();
        OrganizationId = record.OrganizationId;
        WorkspaceId = record.WorkspaceId;
        ActorId = record.UpdatedBy;
        TargetId = record.Id;
        TargetType = record.GetType().Name;
        Action = action;
        Timestamp = record.UpdatedAt;
        CorrelationId = correlationId;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid TargetId { get; private set; }
    public string TargetType { get; private set; } = null!;
    public string Action { get; private set; } = null!;
    public DateTimeOffset Timestamp { get; private set; }
    public Guid CorrelationId { get; private set; }
}
