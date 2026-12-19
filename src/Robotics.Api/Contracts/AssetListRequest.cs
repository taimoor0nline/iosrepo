using System.Globalization;
using System.Text.RegularExpressions;
using Robotics.Application.Lists;
using Robotics.Domain.Assets;

namespace Robotics.Api.Contracts;

public sealed class AssetListRequest
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    public string? Search { get; init; }
    public string SortBy { get; init; } = "code";
    public string SortDirection { get; init; } = "asc";
    public string? Status { get; init; }
    public Guid? CreatedBy { get; init; }
    public Guid? UpdatedBy { get; init; }
    public string? CreatedFrom { get; init; }
    public string? CreatedToExclusive { get; init; }
    public string? UpdatedFrom { get; init; }
    public string? UpdatedToExclusive { get; init; }

    public AssetListFilters Parse()
    {
        var sort = SortBy switch
        {
            "code" => AssetSortField.Code,
            "name" => AssetSortField.Name,
            "status" => AssetSortField.Status,
            "createdAt" => AssetSortField.CreatedAt,
            "updatedAt" => AssetSortField.UpdatedAt,
            "createdBy" => AssetSortField.CreatedBy,
            "updatedBy" => AssetSortField.UpdatedBy,
            _ => throw new ArgumentException("Unsupported asset sort field.", nameof(SortBy))
        };
        var descending = SortDirection switch
        {
            "asc" => false,
            "desc" => true,
            _ => throw new ArgumentException("Sort direction must be asc or desc.", nameof(SortDirection))
        };
        AssetStatus? status = Status switch
        {
            null => null,
            "planned" => AssetStatus.Planned,
            "active" => AssetStatus.Active,
            "inactive" => AssetStatus.Inactive,
            _ => throw new ArgumentException("Unsupported asset status.", nameof(Status))
        };
        var audit = new AuditFilter(
            new DateRange(ParseDate(CreatedFrom, nameof(CreatedFrom)), ParseDate(CreatedToExclusive, nameof(CreatedToExclusive))),
            new DateRange(ParseDate(UpdatedFrom, nameof(UpdatedFrom)), ParseDate(UpdatedToExclusive, nameof(UpdatedToExclusive))),
            CreatedBy, UpdatedBy);
        return new AssetListFilters(new ListQuery(Page, PageSize, Search, descending, audit), sort, status);
    }

    private static DateTimeOffset? ParseDate(string? value, string field)
    {
        if (value is null) return null;
        if (!Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$",
                RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            throw new ArgumentException("Expected ISO 8601 timestamp with explicit offset.", field);
        return parsed.ToUniversalTime();
    }
}

public sealed record AssetListFilters(ListQuery Query, AssetSortField SortBy, AssetStatus? Status);
