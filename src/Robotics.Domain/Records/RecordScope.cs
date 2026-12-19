namespace Robotics.Domain.Records;

public sealed record RecordScope
{
    public RecordScope(Guid organizationId, Guid workspaceId)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("Organization is required.", nameof(organizationId));
        if (workspaceId == Guid.Empty)
            throw new ArgumentException("Workspace is required.", nameof(workspaceId));

        OrganizationId = organizationId;
        WorkspaceId = workspaceId;
    }

    public Guid OrganizationId { get; }
    public Guid WorkspaceId { get; }
}
