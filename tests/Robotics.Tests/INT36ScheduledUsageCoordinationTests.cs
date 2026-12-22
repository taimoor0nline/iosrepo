#nullable enable
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Integrations;
using Robotics.Infrastructure.Integrations;
using Xunit;

namespace Robotics.Tests;

public sealed class INT36ScheduledUsageCoordinationTests
{
    [Fact]
    public async Task Concurrent_replicas_share_cycle_budget_and_cursor_and_recover_expired_claim()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var db = database.Open()) await db.Database.MigrateAsync();
        await using var sourceA = NpgsqlDataSource.Create(database.ConnectionString);
        await using var sourceB = NpgsqlDataSource.Create(database.ConnectionString);
        var a = new PostgresScheduledUsageCoordinator(sourceA);
        var b = new PostgresScheduledUsageCoordinator(sourceB);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;

        var claims = await Task.WhenAll(a.TryAcquireAsync(5, 3, ct), b.TryAcquireAsync(5, 3, ct));
        var cycle = Assert.Single(claims.OfType<ScheduledUsageCycle>());
        Assert.Equal(0, cycle.Offset);
        Assert.True(await a.IsCurrentAsync(cycle.Token, ct));
        Assert.Null(await b.TryAcquireAsync(5, 3, ct));
        Assert.False(await b.FinishAsync(Guid.NewGuid(), ScheduledUsageOutcome.Finished, ct));
        Assert.True(await a.FinishAsync(cycle.Token, ScheduledUsageOutcome.WorkspaceError, ct));
        Assert.False(await a.IsCurrentAsync(cycle.Token, ct));
        Assert.Null(await b.TryAcquireAsync(5, 3, ct)); // shared post-cycle cooldown
        Assert.Equal("workspace-error", await OutcomeAsync(sourceA, ct));

        await ExecuteAsync(sourceA, "UPDATE scheduled_usage_coordination SET next_eligible_at = clock_timestamp() - interval '1 second'", ct);
        var second = Assert.IsType<ScheduledUsageCycle>(await b.TryAcquireAsync(5, 3, ct));
        Assert.Equal(3, second.Offset);
        Assert.Equal("running", await OutcomeAsync(sourceA, ct));
        Assert.False(await a.FinishAsync(cycle.Token, ScheduledUsageOutcome.Finished, ct));

        // Simulate the database-visible expiry of a crashed process, not a real-time sleep.
        await ExecuteAsync(sourceA, """
            UPDATE scheduled_usage_coordination SET lease_until = clock_timestamp() - interval '1 second',
                next_eligible_at = clock_timestamp() - interval '1 second'
            """, ct);
        Assert.False(await b.IsCurrentAsync(second.Token, ct));
        var replacement = Assert.IsType<ScheduledUsageCycle>(await a.TryAcquireAsync(5, 3, ct));
        Assert.Equal(1, replacement.Offset);
        Assert.False(await b.FinishAsync(second.Token, ScheduledUsageOutcome.Finished, ct));
        Assert.True(await a.FinishAsync(replacement.Token, ScheduledUsageOutcome.Cancelled, ct));
        Assert.Equal("cancelled", await OutcomeAsync(sourceA, ct));

        // A mapping-count change can safely normalize the persisted offset.
        await ExecuteAsync(sourceA, "UPDATE scheduled_usage_coordination SET next_offset=2147483647,next_eligible_at='-infinity'", ct);
        var resized = Assert.IsType<ScheduledUsageCycle>(await b.TryAcquireAsync(2, 2, ct));
        Assert.Equal(1, resized.Offset);
        Assert.True(await b.FinishAsync(resized.Token, ScheduledUsageOutcome.Finished, ct));
    }

    [Fact]
    public async Task Missing_or_invalid_coordinator_never_produces_a_claim()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var source = NpgsqlDataSource.Create(db.ConnectionString);
        var service = new PostgresScheduledUsageCoordinator(source);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.TryAcquireAsync(2, 3, default));
        await Assert.ThrowsAsync<PostgresException>(() => service.TryAcquireAsync(2, 1, default));
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql, CancellationToken ct)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string?> OutcomeAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        await using var command = source.CreateCommand("SELECT last_outcome FROM scheduled_usage_coordination");
        return (string?)await command.ExecuteScalarAsync(ct);
    }
}
