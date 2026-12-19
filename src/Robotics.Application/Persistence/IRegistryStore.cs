using Robotics.Domain.Records;

namespace Robotics.Application.Persistence;

// Every scope must originate in verified authorization, not a route/header value.
public interface IRegistryStore
{
    void Add<T>(RecordScope authorizedScope, T record) where T : AuditedRecord;
    Task<T?> FindAsync<T>(RecordScope authorizedScope, Guid id, CancellationToken cancellationToken = default)
        where T : AuditedRecord;
    Task<int> SaveAsync(RecordScope authorizedScope, Guid correlationId, CancellationToken cancellationToken = default);
}
