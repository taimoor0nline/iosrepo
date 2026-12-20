using Robotics.Domain.Records;

namespace Robotics.Application.Edge;

public sealed record TelemetryCapacity(DateTimeOffset CalculatedAt,DateTimeOffset ReceivedFrom,
    long ApprovedChannels,long ConfiguredDailySamples,long ScheduledChannels,long EvidenceHeldChannels,
    long ChannelsWithoutScheduledRetention,long ScheduledAboveDailyPurgeLimit,int DailyPurgeLimit,
    int FixtureReceived,int MeasuredReceived,bool FixtureCountCapped,bool MeasuredCountCapped,bool ScheduledWorkerEnabled);
public interface ITelemetryCapacity
{
    Task<TelemetryCapacity> ReadAsync(RecordScope scope,bool workerEnabled,CancellationToken ct);
}
