namespace Robotics.Domain.Records;

public abstract class AuditedRecord
{
    protected AuditedRecord(Guid id, RecordScope scope, Guid actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (id == Guid.Empty)
            throw new ArgumentException("Record ID is required.", nameof(id));
        ValidateActor(actor);
        if (now == default)
            throw new ArgumentOutOfRangeException(nameof(now));

        Id = id;
        OrganizationId = scope.OrganizationId;
        WorkspaceId = scope.WorkspaceId;
        CreatedBy = UpdatedBy = actor;
        CreatedAt = UpdatedAt = now.ToUniversalTime();
        Version = Guid.NewGuid();
    }

    public Guid Id { get; }
    public Guid OrganizationId { get; }
    public Guid WorkspaceId { get; }
    public Guid CreatedBy { get; }
    public DateTimeOffset CreatedAt { get; }
    public Guid UpdatedBy { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid Version { get; private set; }

    protected void ValidateModification(Guid actor, DateTimeOffset now, Guid expectedVersion)
    {
        ValidateActor(actor);
        if (expectedVersion != Version)
            throw new RecordVersionConflictException();
        if (now < UpdatedAt)
            throw new ArgumentOutOfRangeException(nameof(now), "Update time cannot precede the last change.");
    }

    protected void MarkModified(Guid actor, DateTimeOffset now)
    {
        UpdatedBy = actor;
        UpdatedAt = now.ToUniversalTime();
        Version = Guid.NewGuid();
    }

    private static void ValidateActor(Guid actor)
    {
        if (actor == Guid.Empty)
            throw new ArgumentException("An authenticated actor is required.", nameof(actor));
    }
}

public sealed class RecordVersionConflictException : InvalidOperationException
{
    public RecordVersionConflictException() : base("The record has changed since it was read.") { }
}
