using Robotics.Domain.Assets;
using Robotics.Domain.Records;

namespace Robotics.Application.Lists;

public enum AssetSortField
{
    Code,
    Name,
    Status,
    CreatedAt,
    UpdatedAt,
    CreatedBy,
    UpdatedBy,
    LocationId
}

public static class AssetLists
{
    public static PreparedList<AssetRecord> Prepare(IQueryable<AssetRecord> source,
        RecordScope authorizedScope, ListQuery query, AssetSortField sortBy = AssetSortField.Code,
        AssetStatus? status = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(sortBy))
            throw new ArgumentOutOfRangeException(nameof(sortBy));
        if (status is { } requestedStatus && !Enum.IsDefined(requestedStatus))
            throw new ArgumentOutOfRangeException(nameof(status));

        var scoped = ScopedLists.InWorkspace(source, authorizedScope);
        var filtered = query.Audit.Apply(scoped);
        if (status is { } selectedStatus)
            filtered = filtered.Where(x => x.Status == selectedStatus);
        if (query.Search is { } search)
            filtered = filtered.Where(x => x.Code.Contains(search) || x.Name.Contains(search));

        var ordered = (sortBy, query.Descending) switch
        {
            (AssetSortField.LocationId, false) => filtered.OrderBy(x => x.LocationId),
            (AssetSortField.LocationId, true) => filtered.OrderByDescending(x => x.LocationId),
            (AssetSortField.Code, false) => filtered.OrderBy(x => x.Code),
            (AssetSortField.Code, true) => filtered.OrderByDescending(x => x.Code),
            (AssetSortField.Name, false) => filtered.OrderBy(x => x.Name),
            (AssetSortField.Name, true) => filtered.OrderByDescending(x => x.Name),
            (AssetSortField.Status, false) => filtered.OrderBy(x => x.Status),
            (AssetSortField.Status, true) => filtered.OrderByDescending(x => x.Status),
            (AssetSortField.CreatedAt, false) => filtered.OrderBy(x => x.CreatedAt),
            (AssetSortField.CreatedAt, true) => filtered.OrderByDescending(x => x.CreatedAt),
            (AssetSortField.UpdatedAt, false) => filtered.OrderBy(x => x.UpdatedAt),
            (AssetSortField.UpdatedAt, true) => filtered.OrderByDescending(x => x.UpdatedAt),
            (AssetSortField.CreatedBy, false) => filtered.OrderBy(x => x.CreatedBy),
            (AssetSortField.CreatedBy, true) => filtered.OrderByDescending(x => x.CreatedBy),
            (AssetSortField.UpdatedBy, false) => filtered.OrderBy(x => x.UpdatedBy),
            (AssetSortField.UpdatedBy, true) => filtered.OrderByDescending(x => x.UpdatedBy),
            _ => throw new ArgumentOutOfRangeException(nameof(sortBy))
        };

        return ScopedLists.Page(scoped, filtered, ordered, query);
    }
}
