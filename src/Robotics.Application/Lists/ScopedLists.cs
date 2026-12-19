using Robotics.Domain.Records;

namespace Robotics.Application.Lists;

// Providers can materialize the three queries asynchronously in a consistent read transaction.
public sealed record PreparedList<T>(
    IQueryable<T> Scoped,
    IQueryable<T> Filtered,
    IQueryable<T> Items,
    int Page,
    int PageSize) where T : AuditedRecord;

internal static class ScopedLists
{
    // Supply a scope established by backend authorization, never an unverified request value.
    public static IQueryable<T> InWorkspace<T>(IQueryable<T> source, RecordScope authorizedScope)
        where T : AuditedRecord
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(authorizedScope);
        var organizationId = authorizedScope.OrganizationId;
        var workspaceId = authorizedScope.WorkspaceId;
        return source.Where(x => x.OrganizationId == organizationId && x.WorkspaceId == workspaceId);
    }

    public static PreparedList<T> Page<T>(IQueryable<T> scoped, IQueryable<T> filtered,
        IOrderedQueryable<T> ordered, ListQuery query) where T : AuditedRecord =>
        new(scoped, filtered, ordered.ThenBy(x => x.Id).Skip(query.Offset).Take(query.PageSize),
            query.Page, query.PageSize);
}
