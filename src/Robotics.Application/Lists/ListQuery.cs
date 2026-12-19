using Robotics.Domain.Records;

namespace Robotics.Application.Lists;

public sealed record DateRange
{
    public DateRange(DateTimeOffset? from = null, DateTimeOffset? toExclusive = null)
    {
        if (from.HasValue && toExclusive.HasValue && from.Value >= toExclusive.Value)
            throw new ArgumentException("Start must precede the exclusive end.", nameof(toExclusive));
        From = from?.ToUniversalTime();
        ToExclusive = toExclusive?.ToUniversalTime();
    }

    public DateTimeOffset? From { get; }
    public DateTimeOffset? ToExclusive { get; }
}

public sealed record AuditFilter
{
    public AuditFilter(DateRange? created = null, DateRange? updated = null, Guid? createdBy = null,
        Guid? updatedBy = null)
    {
        if (createdBy == Guid.Empty)
            throw new ArgumentException("Actor ID cannot be empty.", nameof(createdBy));
        if (updatedBy == Guid.Empty)
            throw new ArgumentException("Actor ID cannot be empty.", nameof(updatedBy));
        Created = created;
        Updated = updated;
        CreatedBy = createdBy;
        UpdatedBy = updatedBy;
    }

    public DateRange? Created { get; }
    public DateRange? Updated { get; }
    public Guid? CreatedBy { get; }
    public Guid? UpdatedBy { get; }

    public IQueryable<T> Apply<T>(IQueryable<T> source) where T : AuditedRecord
    {
        if (Created?.From is { } createdFrom)
            source = source.Where(x => x.CreatedAt >= createdFrom);
        if (Created?.ToExclusive is { } createdEnd)
            source = source.Where(x => x.CreatedAt < createdEnd);
        if (Updated?.From is { } updatedFrom)
            source = source.Where(x => x.UpdatedAt >= updatedFrom);
        if (Updated?.ToExclusive is { } updatedEnd)
            source = source.Where(x => x.UpdatedAt < updatedEnd);
        if (CreatedBy is { } creator)
            source = source.Where(x => x.CreatedBy == creator);
        if (UpdatedBy is { } updater)
            source = source.Where(x => x.UpdatedBy == updater);
        return source;
    }
}

public sealed record ListQuery
{
    public ListQuery(int page = 1, int pageSize = 25, string? search = null,
        bool descending = false, AuditFilter? audit = null)
    {
        if (page < 1)
            throw new ArgumentOutOfRangeException(nameof(page));
        if (pageSize is not (10 or 25 or 50 or 100))
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        if ((long)(page - 1) * pageSize > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(page), "Page offset is too large.");

        var term = search?.Trim();
        if (term?.Length > 100)
            throw new ArgumentException("Search cannot exceed 100 characters.", nameof(search));

        Page = page;
        PageSize = pageSize;
        Search = string.IsNullOrEmpty(term) ? null : term;
        Descending = descending;
        Audit = audit ?? new AuditFilter();
    }

    public int Page { get; }
    public int PageSize { get; }
    public int Offset => (Page - 1) * PageSize;
    public string? Search { get; }
    public bool Descending { get; }
    public AuditFilter Audit { get; }
}
