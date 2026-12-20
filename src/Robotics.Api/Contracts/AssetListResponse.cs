using Robotics.Application.Lists;
using Robotics.Domain.Assets;

namespace Robotics.Api.Contracts;

public sealed record AssetListItem(Guid Id, Guid SiteId, Guid? LocationId, string Code, string Name, string Status,
    Guid CreatedBy, DateTimeOffset CreatedAt, Guid UpdatedBy, DateTimeOffset UpdatedAt, Guid Version)
{
    public static AssetListItem From(AssetRecord record) => new(
        record.Id, record.SiteId, record.LocationId, record.Code, record.Name,
        record.Status switch
        {
            AssetStatus.Planned => "planned",
            AssetStatus.Active => "active",
            AssetStatus.Inactive => "inactive",
            _ => throw new InvalidOperationException("Unknown asset registry status.")
        },
        record.CreatedBy, record.CreatedAt, record.UpdatedBy, record.UpdatedAt, record.Version);
}

public sealed record AssetListResponse(IReadOnlyList<AssetListItem> Items, int Page, int PageSize,
    long TotalCount, long UnfilteredCount)
{
    public static AssetListResponse From(PageResult<AssetRecord> result) => new(
        result.Items.Select(AssetListItem.From).ToArray(), result.Page, result.PageSize,
        result.TotalCount, result.UnfilteredCount);
}
