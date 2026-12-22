using Npgsql;
using Robotics.Application.Integrations;

namespace Robotics.Infrastructure.Integrations;

// One atomic claim against the shared registry; database time is authoritative.
// The worker's four-minute cancellation budget leaves margin before the
// five-minute crash-recovery lease expires.
public sealed class PostgresScheduledUsageCoordinator(NpgsqlDataSource source) : IScheduledUsageCoordinator
{
    public async Task<ScheduledUsageCycle?> TryAcquireAsync(int mappingCount, int batchSize, CancellationToken ct)
    {
        if (mappingCount < 1 || batchSize < 1 || batchSize > mappingCount ||
            batchSize > CommercialSettings.MaxScheduledWorkspacesPerCycle)
            throw new ArgumentOutOfRangeException(nameof(batchSize));

        await using var command = source.CreateCommand("""
            UPDATE scheduled_usage_coordination
            SET next_offset = ((next_offset % @count)::bigint + @batch) % @count,
                lease_token = @token, lease_until = clock_timestamp() + interval '5 minutes',
                next_eligible_at = clock_timestamp() + interval '30 seconds',
                last_started_at = clock_timestamp(), last_outcome = 'running'
            WHERE singleton AND next_eligible_at <= clock_timestamp()
                AND (lease_until IS NULL OR lease_until <= clock_timestamp())
            RETURNING ((next_offset::bigint - @batch + @count) % @count)::integer
            """);
        command.CommandTimeout = 5;
        command.Parameters.AddWithValue("count", mappingCount);
        command.Parameters.AddWithValue("batch", batchSize);
        var token = Guid.NewGuid();
        command.Parameters.AddWithValue("token", token);
        return await command.ExecuteScalarAsync(ct) is int offset ? new(token, offset) : null;
    }

    public async Task<bool> IsCurrentAsync(Guid token, CancellationToken ct)
    {
        await using var command = source.CreateCommand("""
            SELECT EXISTS(SELECT 1 FROM scheduled_usage_coordination
                WHERE singleton AND lease_token = @token AND lease_until > clock_timestamp())
            """);
        command.CommandTimeout = 5;
        command.Parameters.AddWithValue("token", token);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> FinishAsync(Guid token, ScheduledUsageOutcome outcome, CancellationToken ct)
    {
        var label = outcome switch
        {
            ScheduledUsageOutcome.Finished => "finished",
            ScheduledUsageOutcome.WorkspaceError => "workspace-error",
            ScheduledUsageOutcome.Cancelled => "cancelled",
            ScheduledUsageOutcome.Deadline => "deadline",
            _ => throw new ArgumentOutOfRangeException(nameof(outcome))
        };
        await using var command = source.CreateCommand("""
            UPDATE scheduled_usage_coordination SET lease_token = NULL, lease_until = NULL,
                next_eligible_at = clock_timestamp() + interval '30 seconds',
                last_finished_at = clock_timestamp(), last_outcome = @outcome
            WHERE singleton AND lease_token = @token AND lease_until > clock_timestamp()
            """);
        command.CommandTimeout = 5;
        command.Parameters.AddWithValue("token", token);
        command.Parameters.AddWithValue("outcome", label);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
