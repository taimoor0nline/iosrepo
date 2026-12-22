namespace Robotics.Application.Integrations;

// The persisted cursor is advanced at claim time. A crashed cycle is not
// replayed as a unit; individual receipt claims remain independently retryable.
public sealed record ScheduledUsageCycle(Guid Token, int Offset);
public enum ScheduledUsageOutcome { Finished, WorkspaceError, Cancelled, Deadline }

public interface IScheduledUsageCoordinator
{
    Task<ScheduledUsageCycle?> TryAcquireAsync(int mappingCount, int batchSize, CancellationToken ct);
    Task<bool> IsCurrentAsync(Guid token, CancellationToken ct);
    Task<bool> FinishAsync(Guid token, ScheduledUsageOutcome outcome, CancellationToken ct);
}
