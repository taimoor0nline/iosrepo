using Npgsql;
using Robotics.Application.Identity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresApiRateLimitStore(NpgsqlDataSource source) : IApiRateLimitStore
{
    public async Task<ApiRateClaim> TryClaimAsync(ApiRateLane lane, byte[] bucket, int limit, CancellationToken ct)
    {
        if (!Enum.IsDefined(lane) || bucket.Length != 32 || limit is < 1 or > 100_000)
            throw new ArgumentException("Invalid rate limit bucket or budget.");

        // One row per lane/key. The conflicting row is locked by PostgreSQL;
        // eligibility is checked after that lock, never by a client read then write.
        // statement_timestamp keeps expiry and usage resets consistent within a claim.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        await using var claim = source.CreateCommand("""
            INSERT INTO api_rate_limit_windows AS current_window (lane, bucket, window_until, used)
                VALUES (@lane, @bucket, statement_timestamp() + interval '1 minute', 1)
            ON CONFLICT (lane, bucket) DO UPDATE
            SET used = CASE WHEN current_window.window_until <= statement_timestamp()
                            THEN 1 ELSE current_window.used + 1 END,
                window_until = CASE WHEN current_window.window_until <= statement_timestamp()
                                    THEN statement_timestamp() + interval '1 minute'
                                    ELSE current_window.window_until END
            WHERE current_window.window_until <= statement_timestamp() OR current_window.used < @limit
            RETURNING true
            """);
        claim.CommandTimeout = 2;
        claim.Parameters.AddWithValue("lane", (short)lane);
        claim.Parameters.AddWithValue("bucket", bucket);
        claim.Parameters.AddWithValue("limit", limit);
        if (await claim.ExecuteScalarAsync(deadline.Token) is true)
            return new ApiRateClaim(true, 0);

        // Exhausted claims never rewrite or extend the window. A concurrent
        // expiry can produce a shorter (or new-window) retry, never a bypass.
        await using var retry = source.CreateCommand("""
            SELECT greatest(1, least(60, ceil(extract(epoch FROM (window_until - statement_timestamp())))))::integer
            FROM api_rate_limit_windows WHERE lane = @lane AND bucket = @bucket
            """);
        retry.CommandTimeout = 2;
        retry.Parameters.AddWithValue("lane", (short)lane);
        retry.Parameters.AddWithValue("bucket", bucket);
        return new ApiRateClaim(false, await retry.ExecuteScalarAsync(deadline.Token) is int seconds ? seconds : 1);
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        await using var command = source.CreateCommand("""
            WITH expired AS (
                SELECT lane, bucket FROM api_rate_limit_windows
                WHERE window_until < statement_timestamp() - interval '5 minutes'
                ORDER BY window_until LIMIT 1000 FOR UPDATE SKIP LOCKED
            )
            DELETE FROM api_rate_limit_windows AS w USING expired AS e
            WHERE w.lane=e.lane AND w.bucket=e.bucket
            """);
        command.CommandTimeout = 2;
        return await command.ExecuteNonQueryAsync(deadline.Token);
    }
}
