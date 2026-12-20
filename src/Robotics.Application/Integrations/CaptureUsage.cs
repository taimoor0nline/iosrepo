using Robotics.Application.Identity;
using Robotics.Domain.Records;

namespace Robotics.Application.Integrations;
public sealed record CaptureUsageReport(DateTimeOffset From,DateTimeOffset ToExclusive,long FixtureCaptures,long FixtureSamples,
    long MeasuredCaptures,long MeasuredSamples)
{
    public string Meaning=>"server-generated-captures-not-billing";
}
public interface ICaptureUsage
{
    Task RecordAsync(SessionPrincipal actor,Guid assetId,Guid channelId,string sourceKind,int samples,CancellationToken ct);
    Task<CaptureUsageReport> ReadAsync(RecordScope scope,DateTimeOffset from,DateTimeOffset toExclusive,CancellationToken ct);
}
