using Robotics.Domain.Records;

namespace Robotics.Domain.Registry;

public enum ActorKind { User, Service }

// Stable historical principal reference, not a credential or permission assignment.
public sealed class ActorRecord
{
    private ActorRecord() { }
    public ActorRecord(Guid id, RecordScope scope, ActorKind kind, string displayName)
    {
        ArgumentNullException.ThrowIfNull(scope);
        Id = RegistryValidation.Id(id, nameof(id));
        OrganizationId = scope.OrganizationId;
        WorkspaceId = scope.WorkspaceId;
        Kind = Enum.IsDefined(kind) ? kind : throw new ArgumentOutOfRangeException(nameof(kind));
        DisplayName = RegistryValidation.Text(displayName, 200, nameof(displayName));
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public ActorKind Kind { get; private set; }
    public string DisplayName { get; private set; } = null!;
}
