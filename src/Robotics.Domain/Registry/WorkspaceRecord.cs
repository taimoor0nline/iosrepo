using Robotics.Domain.Records;

namespace Robotics.Domain.Registry;

// Persistence anchor only; workspace provisioning and membership belong to R05.
public sealed class WorkspaceRecord
{
    private WorkspaceRecord() { }
    public WorkspaceRecord(RecordScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        OrganizationId = scope.OrganizationId;
        WorkspaceId = scope.WorkspaceId;
    }

    public Guid OrganizationId { get; private set; }
    public Guid WorkspaceId { get; private set; }
}
