using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Robotics.Application.Identity;

namespace Robotics.Api;

internal sealed class ActorRateLimits
{
    public int ReadsPerMinute { get; init; } = 600;
    public int WritesPerMinute { get; init; } = 240;
    public int ReportsPerMinute { get; init; } = 180;
    public int ProviderCallsPerMinute { get; init; } = 60;

    internal static ActorRateLimits Load(IConfiguration configuration)
    {
        var limits = configuration.GetSection("ApiRateLimits").Get<ActorRateLimits>() ?? new();
        if (new[] { limits.ReadsPerMinute, limits.WritesPerMinute, limits.ReportsPerMinute, limits.ProviderCallsPerMinute }
            .Any(value => value is < 1 or > 100_000))
            throw new InvalidOperationException("ApiRateLimits budgets must be between 1 and 100000 per minute.");
        return limits;
    }
}

// Existing pre-authentication IP budgets stay in front of session verification.
// The second stage partitions only on verified identity and a bounded operation set.
internal sealed class ActorRequestLimiter : IMiddleware, IDisposable
{
    private enum Operation { Read, Write, Report, Provider }
    private readonly record struct Bucket(Guid Organization, Guid Workspace, Guid Actor, Operation Operation);
    private readonly PartitionedRateLimiter<Bucket> limiter;

    public ActorRequestLimiter(ActorRateLimits limits)
    {
        limiter = PartitionedRateLimiter.Create<Bucket, Bucket>(bucket =>
            RateLimitPartition.GetFixedWindowLimiter(bucket, key => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                PermitLimit = key.Operation switch
                {
                    Operation.Write => limits.WritesPerMinute,
                    Operation.Report => limits.ReportsPerMinute,
                    Operation.Provider => limits.ProviderCallsPerMinute,
                    _ => limits.ReadsPerMinute
                }
            }));
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var endpoint = context.GetEndpoint();
        var actor = context.Features.Get<SessionPrincipal>();
        if (actor is null || endpoint is null || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            await next(context);
            return;
        }

        // Matched patterns ensure case variations, record IDs and query parameters
        // cannot introduce extra partitions. Preserve revocation when a write budget is exhausted.
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText?.TrimEnd('/') ?? "";
        if (route is "/api/v1/identity/logout" or "/api/v1/identity/sessions/{id:guid}"
            or "/api/v1/identity/users/{id:guid}/sessions")
        {
            await next(context);
            return;
        }

        var operation = Classify(route, context.Request.Method);
        using var lease = limiter.AttemptAcquire(new Bucket(actor.Scope.OrganizationId,
            actor.Scope.WorkspaceId, actor.ActorId, operation));
        if (!lease.IsAcquired)
        {
            await RejectAsync(context, lease);
            return;
        }
        await next(context);
    }

    private static Operation Classify(string route, string method)
    {
        if (route.StartsWith("/api/v1/integrations/", StringComparison.Ordinal) ||
            route is "/api/v1/workspace/commercial-status" or "/api/v1/workspace/commercial-directory"
                or "/api/v1/workspace/usage-delivery" or "/api/v1/workspace/usage-reconciliation" or "/kinematics/forward")
            return Operation.Provider;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) return Operation.Write;
        if (route is "/api/v1/fleet" or "/api/v1/telemetry-retention/capacity"
                or "/api/v1/telemetry-retention/{id:guid}/preview" ||
            route.EndsWith("/artifact/download", StringComparison.Ordinal) ||
            route[(route.LastIndexOf('/') + 1)..] is "artifact" or "handover-package" or "pilot-evidence"
                or "pilot-workflow" or "oem" or "export" or "recording" or "trend" or "capture-usage")
            return Operation.Report;
        return Operation.Read;
    }

    internal static async ValueTask RejectAsync(HttpContext context, RateLimitLease lease)
    {
        var retry = lease.TryGetMetadata(MetadataName.RetryAfter, out var delay)
            ? Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds)) : 60;
        context.Response.Headers.RetryAfter = retry.ToString(CultureInfo.InvariantCulture);
        await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
            title: "Request limit reached. Retry after the indicated interval.").ExecuteAsync(context);
    }

    public void Dispose() => limiter.Dispose();
}
