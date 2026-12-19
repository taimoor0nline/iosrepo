using Microsoft.EntityFrameworkCore;
using Robotics.Application.Persistence;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Persistence;

public sealed class RegistryStore(RegistryDbContext context) : IRegistryStore
{
    public void Add<T>(RecordScope authorizedScope, T record) where T : AuditedRecord
    {
        ArgumentNullException.ThrowIfNull(record);
        RequireScope(authorizedScope, record);
        context.Set<T>().Add(record);
    }

    public Task<T?> FindAsync<T>(RecordScope authorizedScope, Guid id, CancellationToken cancellationToken = default)
        where T : AuditedRecord
    {
        ArgumentNullException.ThrowIfNull(authorizedScope);
        return context.Set<T>().SingleOrDefaultAsync(x =>
            x.OrganizationId == authorizedScope.OrganizationId &&
            x.WorkspaceId == authorizedScope.WorkspaceId && x.Id == id, cancellationToken);
    }

    public async Task<int> SaveAsync(RecordScope authorizedScope, Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorizedScope);
        if (correlationId == Guid.Empty)
            throw new ArgumentException("Correlation ID is required.", nameof(correlationId));

        var changes = context.ChangeTracker.Entries()
            .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToArray();
        var events = new List<RegistryAuditEvent>();
        foreach (var entry in changes)
        {
            if (entry.Entity is not AuditedRecord record || entry.State == EntityState.Deleted)
                throw new InvalidOperationException("Only registry creation and updates are supported by this store.");

            RequireScope(authorizedScope, record);
            if (entry.State == EntityState.Modified &&
                (entry.Property(nameof(AuditedRecord.Version)).OriginalValue?.Equals(record.Version) != false ||
                 entry.Property(nameof(AuditedRecord.CreatedAt)).IsModified ||
                 entry.Property(nameof(AuditedRecord.CreatedBy)).IsModified))
                throw new InvalidOperationException("Changes must rotate the version without changing creation audit fields.");

            events.Add(new RegistryAuditEvent(record, entry.State == EntityState.Added ? "created" : "updated", correlationId));
        }

        context.AuditEvents.AddRange(events);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return changes.Length;
        }
        catch (DbUpdateConcurrencyException)
        {
            DetachEvents(events);
            throw new RecordVersionConflictException();
        }
        catch
        {
            DetachEvents(events);
            throw;
        }
    }

    private void DetachEvents(IEnumerable<RegistryAuditEvent> events)
    {
        foreach (var audit in events)
            context.Entry(audit).State = EntityState.Detached;
    }

    private static void RequireScope(RecordScope scope, AuditedRecord record)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (record.OrganizationId != scope.OrganizationId || record.WorkspaceId != scope.WorkspaceId)
            throw new ArgumentException("Record is outside the authorized workspace.", nameof(record));
    }
}
