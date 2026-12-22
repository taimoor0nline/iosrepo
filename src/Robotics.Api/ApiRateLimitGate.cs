using System.Globalization;
using Npgsql;
using Robotics.Application.Identity;

namespace Robotics.Api;

// An unavailable shared quota store must not silently revert to independent
// process budgets or permit an uncounted authentication/provider request.
internal sealed class ApiRateLimitGate(IApiRateLimitStore? store)
{
    public async Task<bool> AllowAsync(HttpContext context, ApiRateLane lane, byte[] bucket, int limit)
    {
        try
        {
            if (store is not null)
            {
                var claim = await store.TryClaimAsync(lane, bucket, limit, context.RequestAborted);
                if (claim.Allowed) return true;
                context.Response.Headers.RetryAfter = claim.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Request limit reached. Retry after the indicated interval.").ExecuteAsync(context);
                return false;
            }
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException ||
            error is OperationCanceledException && !context.RequestAborted.IsCancellationRequested)
        {
            // Do not log bucket contents, request headers or SQL details.
        }

        context.Response.Headers.RetryAfter = "5";
        await Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Request limit verification is temporarily unavailable.").ExecuteAsync(context);
        return false;
    }
}

internal sealed class ApiRateLimitCleanup(IApiRateLimitStore store, ILogger<ApiRateLimitCleanup> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var batch = 0;
            try { batch = await store.PurgeExpiredAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { logger.LogWarning("Rate limit window cleanup unavailable; retrying."); }
            // A full batch signals backlog; bounded deletes and SKIP LOCKED
            // allow cooperating replicas to drain it without blocking claims.
            await Task.Delay(batch == 1000 ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
