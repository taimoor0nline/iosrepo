using Robotics.Application.Identity;
using Robotics.Domain.Records;

namespace Robotics.Application.Integrations;

public sealed record CommercialDirectoryStatus(string State,string? Revision,DateTimeOffset? IssuedAt,int? ActiveSubjects,int? InactiveSubjects);
public interface ICommercialDirectory
{
    Task<CommercialDirectoryStatus> ReadAsync(RecordScope scope,CancellationToken ct);
}
public sealed record UsageDeliveryStatus(string State,string? MetricCode,long Pending,long Accepted,long Expired,long MappingConflict);
public interface ICommercialUsageDelivery
{
    Task<UsageReconciliation> ReconcileAsync(RecordScope scope,DateOnly from,DateOnly to,CancellationToken ct);
    Task<UsageDeliveryStatus> ReadAsync(RecordScope scope,CancellationToken ct);
    Task<UsageDeliveryStatus> SubmitAsync(SessionPrincipal actor,CancellationToken ct);
    Task SubmitScheduledAsync(RecordScope scope,CancellationToken ct);
}
