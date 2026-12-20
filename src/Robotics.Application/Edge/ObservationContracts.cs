using System.Globalization;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Edge;

public sealed record ObservationInput(Guid ChannelId,Guid ApprovedRevision,long Sequence,string ObservedAt,double Value,string Quality);
public sealed record ObservationBatch(ObservationInput[] Samples);
public sealed record ObservationReceipt(int Accepted,int Duplicates);
public sealed record ObservationEntry(Guid Id,Guid ChannelId,Guid ApprovedRevision,Guid AssetId,Guid GatewayId,Guid SiteId,
    string ChannelCode,string Protocol,string SourceKind,string Unit,int Generation,long Sequence,
    DateTimeOffset ObservedAt,DateTimeOffset ReceivedAt,double Value,string Quality);
public sealed record ObservationFilters(ListQuery Query,Guid? ChannelId,DateRange Range,string? Quality,string SortBy,bool Descending);

public sealed record RecordedObservation(long OffsetMilliseconds,ObservationEntry Observation);
public sealed record ObservationRecording(int SchemaVersion,string RecordingKind,Guid ChannelId,
    DateTimeOffset ObservedFrom,DateTimeOffset ObservedToExclusive,DateTimeOffset CapturedAt,RecordedObservation[] Entries);
public interface IObservationStore
{
    Task<ObservationReceipt?> IngestAsync(string? token,ObservationBatch batch,CancellationToken ct);
    Task<PageResult<ObservationEntry>> ReadAsync(RecordScope scope,ObservationFilters filters,CancellationToken ct);
    Task<ObservationRecording> ExportAsync(RecordScope scope,Guid channelId,DateRange range,CancellationToken ct);
    Task<ObservationRecording> RecordAsync(RecordScope scope,Guid channelId,DateRange range,CancellationToken ct);
}
public static class ObservationTime
{
    public static DateTimeOffset Parse(string? value)
    {
        if (value is null || value.Length > 40 || !System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|\+00:00)$",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)) ||
            !DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.None,out var parsed) ||
            parsed.Offset != TimeSpan.Zero)
            throw new ArgumentException("Explicit UTC timestamp required.");
        // PostgreSQL's timestamp resolution is microseconds. Normalize before comparisons, retries and writes.
        return new DateTimeOffset(parsed.Ticks - parsed.Ticks % 10,TimeSpan.Zero);
    }
}
