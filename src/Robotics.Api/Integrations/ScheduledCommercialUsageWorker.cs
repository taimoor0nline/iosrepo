using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Api.Integrations;

// The registry coordinates the scheduled cycle across replicas. Manual delivery
// continues to use the existing transactional receipt claim and idempotency key.
public sealed class ScheduledCommercialUsageWorker(
    IServiceScopeFactory scopes, CommercialSettings settings, IScheduledUsageCoordinator coordinator,
    TimeProvider clock, ILogger<ScheduledCommercialUsageWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.ScheduledUsageDeliveryEnabled || settings.Mappings.Length == 0) return;
        // Stable scope order makes the durable cursor independent of JSON ordering.
        var mappings = settings.Mappings.OrderBy(m => m.OrganizationId).ThenBy(m => m.WorkspaceId).ToArray();
        var count = Math.Min(settings.ScheduledUsageWorkspacesPerCycle, mappings.Length);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var cycle = await coordinator.TryAcquireAsync(mappings.Length, count, stoppingToken);
                    if (cycle is not null) await RunCycleAsync(cycle, mappings, count, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    // Never fall back to uncoordinated scheduling when the database is unavailable.
                    logger.LogError("Scheduled usage coordination failed; pending receipts remain retryable.");
                }
                await Task.Delay(TimeSpan.FromSeconds(30), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task RunCycleAsync(ScheduledUsageCycle cycle, CommercialMapping[] mappings, int count, CancellationToken stoppingToken)
    {
        var batch = Enumerable.Range(0, count)
            .Select(i => mappings[(int)(((long)cycle.Offset + i) % mappings.Length)]).ToArray();
        var outcome = ScheduledUsageOutcome.Finished;
        var errors = 0;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        try
        {
            await Parallel.ForEachAsync(batch, new ParallelOptions
            {
                MaxDegreeOfParallelism = settings.ScheduledUsageParallelism,
                CancellationToken = deadline.Token
            }, async (mapping, ct) =>
            {
                try
                {
                    if (!await coordinator.IsCurrentAsync(cycle.Token, ct))
                    {
                        Interlocked.Increment(ref errors);
                        return;
                    }
                    await using var serviceScope = scopes.CreateAsyncScope();
                    await serviceScope.ServiceProvider.GetRequiredService<ICommercialUsageDelivery>()
                        .SubmitScheduledAsync(new RecordScope(mapping.OrganizationId, mapping.WorkspaceId), ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    Interlocked.Increment(ref errors);
                    logger.LogError("Scheduled usage delivery failed; pending receipts remain retryable.");
                }
            });
            if (errors != 0) outcome = ScheduledUsageOutcome.WorkspaceError;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            outcome = stoppingToken.IsCancellationRequested ? ScheduledUsageOutcome.Cancelled : ScheduledUsageOutcome.Deadline;
        }
        catch (Exception)
        {
            outcome = ScheduledUsageOutcome.WorkspaceError;
            throw;
        }
        finally
        {
            // If the process dies or this bounded completion fails, the database
            // lease expires. A stale token cannot finish a replacement's cycle.
            using var finishDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                if (!await coordinator.FinishAsync(cycle.Token, outcome, finishDeadline.Token))
                    logger.LogWarning("Scheduled usage cycle lease no longer current.");
            }
            catch (Exception) { logger.LogError("Scheduled usage cycle completion unavailable; lease will expire."); }
        }
    }
}
