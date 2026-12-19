using System.Globalization;
using System.Text.RegularExpressions;
using Robotics.Application.Lists;

namespace Robotics.Api.Contracts;

public abstract class RegistryListRequest
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    public string? Search { get; init; }
    public string SortDirection { get; init; } = "asc";
    public Guid? CreatedBy { get; init; }
    public Guid? UpdatedBy { get; init; }
    public string? CreatedFrom { get; init; }
    public string? CreatedToExclusive { get; init; }
    public string? UpdatedFrom { get; init; }
    public string? UpdatedToExclusive { get; init; }

    protected ListQuery ParseCommon()
    {
        var descending = SortDirection switch
        {
            "asc" => false,
            "desc" => true,
            _ => throw new ArgumentException("Sort direction must be asc or desc.", nameof(SortDirection))
        };
        var audit = new AuditFilter(
            new DateRange(ParseDate(CreatedFrom, nameof(CreatedFrom)), ParseDate(CreatedToExclusive, nameof(CreatedToExclusive))),
            new DateRange(ParseDate(UpdatedFrom, nameof(UpdatedFrom)), ParseDate(UpdatedToExclusive, nameof(UpdatedToExclusive))),
            CreatedBy, UpdatedBy);
        return new ListQuery(Page, PageSize, Search, descending, audit);
    }

    private static DateTimeOffset? ParseDate(string? value, string field)
    {
        if (value is null) return null;
        if (value.Length > 35 || !Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$",
                RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            throw new ArgumentException("Expected ISO 8601 timestamp with explicit offset.", field);
        return parsed.ToUniversalTime();
    }
}
