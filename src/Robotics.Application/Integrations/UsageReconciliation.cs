using System.Globalization;

namespace Robotics.Application.Integrations;

public sealed record UsageReconciliation(string State, string? MetricCode, DateOnly From, DateOnly To,
    int? Expected = null, int? Accepted = null, int? Provider = null, int? Matched = null,
    int? Missing = null, int? Unexpected = null, int? Conflicts = null, int? Pending = null, int? Expired = null)
{
    public string InvoiceSettlement => "not-established";
}

public sealed record LocalCaptureReceipt(Guid EventId, DateOnly Day, bool Accepted, bool Expired, bool MappingConflict);
public sealed record ProviderUsageRow(string PublicId, string MetricCode, int Quantity, DateOnly PeriodDate,
    string Source, string? ReferenceId);

public static class UsageReconciliationRules
{
    public const int MaxRows = 10_000;
    public static DateOnly ParseDay(string? value) =>
        DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day)
            ? day : throw new ArgumentException("Expected an inclusive UTC date in yyyy-MM-dd format.");

    public static void Validate(DateOnly from, DateOnly to, DateTimeOffset now)
    {
        if (from == default || from > to || to.DayNumber - from.DayNumber >= 31 ||
            to > DateOnly.FromDateTime(now.UtcDateTime))
            throw new ArgumentException("Select 1–31 inclusive UTC dates through today.");
    }

    public static UsageReconciliation Compare(string metric, DateOnly from, DateOnly to,
        IReadOnlyCollection<LocalCaptureReceipt> local, IReadOnlyCollection<ProviderUsageRow> remote)
    {
        // CorePlatform's product-app usage key is the lowercase compact local UUID.
        // Never match on equal totals, provider row IDs or approximate times.
        var byReference = remote.ToLookup(r => r.ReferenceId, StringComparer.Ordinal);
        var expected = local.Select(e => e.EventId.ToString("N")).ToHashSet(StringComparer.Ordinal);
        int matched = 0, missing = 0, conflicts = 0;
        foreach (var capture in local)
        {
            var rows = byReference[capture.EventId.ToString("N")];
            var row = rows.FirstOrDefault();
            if (capture.MappingConflict) conflicts++;
            else if (row is null) missing++;
            else if (!capture.Accepted || rows.Skip(1).Any() || row.Source != "product-app" ||
                     row.Quantity != 1 || row.PeriodDate != capture.Day) conflicts++;
            else matched++;
        }
        var unexpected = remote.Count(r => r.ReferenceId is null || !expected.Contains(r.ReferenceId));
        var state = missing + unexpected + conflicts > 0 ? "discrepancy" : local.Count == 0 ? "empty" : "matched";
        return new(state,metric,from,to,local.Count,local.Count(e => e.Accepted && !e.MappingConflict),
            remote.Count,matched,missing,unexpected,conflicts,
            local.Count(e => !e.Accepted && !e.MappingConflict && !e.Expired),
            local.Count(e => !e.Accepted && !e.MappingConflict && e.Expired));
    }
}
