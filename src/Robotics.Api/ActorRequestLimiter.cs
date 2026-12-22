using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Robotics.Application.Identity;

namespace Robotics.Api;

internal sealed class ActorRateLimits
{
    public int ReadsPerMinute { get; init; } = 600;
    public int WritesPerMinute { get; init; } = 240;
    public int ReportsPerMinute { get; init; } = 180;
    public int ProviderCallsPerMinute { get; init; } = 60;
    public int LoginPerMinute { get; init; } = 20;
    public int PublicRecoveryPerMinute { get; init; } = 20;
    public int InvitationAcceptPerMinute { get; init; } = 20;
    public int FederatedExchangePerMinute { get; init; } = 20;
    public int CommercialSyncPerMinute { get; init; } = 20;
    public int EdgePerMinute { get; init; } = 120;

    internal static ActorRateLimits Load(IConfiguration configuration)
    {
        var limits = configuration.GetSection("ApiRateLimits").Get<ActorRateLimits>() ?? new();
        if (new[] { limits.ReadsPerMinute, limits.WritesPerMinute, limits.ReportsPerMinute, limits.ProviderCallsPerMinute,
                limits.LoginPerMinute, limits.PublicRecoveryPerMinute, limits.InvitationAcceptPerMinute,
                limits.FederatedExchangePerMinute, limits.CommercialSyncPerMinute, limits.EdgePerMinute }
            .Any(value => value is < 1 or > 100_000))
            throw new InvalidOperationException("ApiRateLimits budgets must be between 1 and 100000 per minute.");
        return limits;
    }
}

// Existing pre-authentication IP budgets stay in front of session verification.
// The second stage partitions only on verified identity and a bounded operation set.
internal sealed class ActorRequestLimiter(ApiRateLimitGate gate, ActorRateLimits limits) : IMiddleware
{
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
        var budget = operation switch
        {
            ApiRateLane.Write => limits.WritesPerMinute,
            ApiRateLane.Report => limits.ReportsPerMinute,
            ApiRateLane.Provider => limits.ProviderCallsPerMinute,
            _ => limits.ReadsPerMinute
        };
        var key = SHA256.HashData(Encoding.ASCII.GetBytes(
            $"{actor.Scope.OrganizationId:D}/{actor.Scope.WorkspaceId:D}/{actor.ActorId:D}"));
        if (await gate.AllowAsync(context, operation, key, budget)) await next(context);
    }

    private static ApiRateLane Classify(string route, string method)
    {
        if (route.StartsWith("/api/v1/integrations/", StringComparison.Ordinal) ||
            route is "/api/v1/workspace/commercial-status" or "/api/v1/workspace/commercial-directory"
                or "/api/v1/workspace/usage-delivery" or "/api/v1/workspace/usage-reconciliation"
                or "/api/v1/workspace/provider-recovery" or "/kinematics/forward")
            return ApiRateLane.Provider;
        if (route is "/api/v1/workspace/audit-export") return ApiRateLane.Report;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) return ApiRateLane.Write;
        if (route is "/api/v1/fleet" or "/api/v1/telemetry-retention/capacity"
                or "/api/v1/telemetry-retention/{id:guid}/preview" ||
            route.EndsWith("/artifact/download", StringComparison.Ordinal) ||
            route[(route.LastIndexOf('/') + 1)..] is "artifact" or "handover-package" or "pilot-evidence"
                or "pilot-workflow" or "oem" or "export" or "recording" or "trend" or "capture-usage")
            return ApiRateLane.Report;
        return ApiRateLane.Read;
    }

}
