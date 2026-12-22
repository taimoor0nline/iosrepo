namespace Robotics.Application.Identity;

// IDs are persisted with the window counters. Leave existing values stable.
public enum ApiRateLane : short
{
    Login = 1, PublicRecovery = 2, InvitationAccept = 3, FederatedExchange = 4,
    CommercialSync = 5, Edge = 6, Read = 7, Write = 8, Report = 9, Provider = 10
}

public readonly record struct ApiRateClaim(bool Allowed, int RetryAfterSeconds);

public interface IApiRateLimitStore
{
    Task<ApiRateClaim> TryClaimAsync(ApiRateLane lane, byte[] bucket, int limit, CancellationToken ct);
    Task<int> PurgeExpiredAsync(CancellationToken ct);
}
