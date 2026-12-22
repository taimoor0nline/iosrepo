using System.Security.Cryptography;
using Microsoft.AspNetCore.RateLimiting;
using Robotics.Application.Identity;

namespace Robotics.Api;

// Reuse the route's named RateLimiting metadata, but claim against the shared
// registry before expensive session verification. Only the remote connection
// IP is used (trusted-proxy processing already happened, if configured).
internal sealed class IpRequestLimiter(ApiRateLimitGate gate, ActorRateLimits limits) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var endpoint = context.GetEndpoint();
        var policy = endpoint?.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        if (policy is null || endpoint!.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null)
        {
            await next(context);
            return;
        }

        var (lane, budget) = policy.PolicyName switch
        {
            "login" => (ApiRateLane.Login, limits.LoginPerMinute),
            "public-recovery" => (ApiRateLane.PublicRecovery, limits.PublicRecoveryPerMinute),
            "invitation-accept" => (ApiRateLane.InvitationAccept, limits.InvitationAcceptPerMinute),
            "federated-exchange" => (ApiRateLane.FederatedExchange, limits.FederatedExchangePerMinute),
            "commercial-sync" => (ApiRateLane.CommercialSync, limits.CommercialSyncPerMinute),
            "edge" => (ApiRateLane.Edge, limits.EdgePerMinute),
            _ => throw new InvalidOperationException("Unknown request limit policy.")
        };

        var ip = context.Connection.RemoteIpAddress;
        if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        var key = SHA256.HashData(ip?.GetAddressBytes() ?? []);
        if (await gate.AllowAsync(context, lane, key, budget)) await next(context);
    }
}
