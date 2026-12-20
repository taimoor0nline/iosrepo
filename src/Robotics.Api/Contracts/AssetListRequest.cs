using Robotics.Application.Lists;
using Robotics.Domain.Assets;

namespace Robotics.Api.Contracts;

public sealed class AssetListRequest : RegistryListRequest
{
    public string SortBy { get; init; } = "code";
    public string? Status { get; init; }

    public AssetListFilters Parse()
    {
        var sort = SortBy switch
        {
            "locationId" => AssetSortField.LocationId,
            "code" => AssetSortField.Code,
            "name" => AssetSortField.Name,
            "status" => AssetSortField.Status,
            "createdAt" => AssetSortField.CreatedAt,
            "updatedAt" => AssetSortField.UpdatedAt,
            "createdBy" => AssetSortField.CreatedBy,
            "updatedBy" => AssetSortField.UpdatedBy,
            _ => throw new ArgumentException("Unsupported asset sort field.", nameof(SortBy))
        };
        AssetStatus? status = Status switch
        {
            null => null,
            "planned" => AssetStatus.Planned,
            "active" => AssetStatus.Active,
            "inactive" => AssetStatus.Inactive,
            _ => throw new ArgumentException("Unsupported asset status.", nameof(Status))
        };
        return new AssetListFilters(ParseCommon(), sort, status);
    }
}

public sealed record AssetListFilters(ListQuery Query, AssetSortField SortBy, AssetStatus? Status);
