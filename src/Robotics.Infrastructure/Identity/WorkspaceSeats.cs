using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Identity;

public sealed class WorkspaceSeats(SeatSettings settings, ICommercialStatus commercial, TimeProvider clock)
{
    internal async Task<(int? Limit, string Source, DateTimeOffset? ExpiresAt)> ReadLimitAsync(RecordScope scope, CancellationToken ct)
    {
        var local = settings.LocalLimit(scope);
        if (settings.CorePlatformFeature is not { } feature)
            return (local, local.HasValue ? "local" : "unlimited", null);
        var result = await commercial.ReadSeatStatusAsync(scope, ct);
        if (result.State != "active" || result.FeatureCode != feature || result.VerifiedAt is null ||
            result.ExpiresAt is not { } expiry || expiry <= clock.GetUtcNow() ||
            result.Ceiling is not { } ceiling || ceiling < 0)
            throw new SeatUnavailableException();
        return local < ceiling ? (local, "local", expiry) : (ceiling, "coreplatform", expiry);
    }

    // Provisioning verifies the empty scope separately. Do not hold a global table lock during HTTP calls.
    internal async Task<DateTimeOffset?> RequireInitialSeatAsync(RecordScope scope, CancellationToken ct)
    {
        var (limit, _, expires) = await ReadLimitAsync(scope, ct);
        if (limit == 0) throw new SeatLimitException();
        return expires;
    }

    // Every addition is serialized with user/role writes by the workspace_scopes row lock.
    // Read committed gives the count a fresh snapshot after a concurrent transaction commits.
    internal async Task RequireAvailableAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        RecordScope scope, CancellationToken ct)
    {
        var (limit, _, expires) = await ReadLimitAsync(scope, ct);
        if (limit is null) return;
        if (await CountAsync(connection, tx, scope, ct) >= limit) throw new SeatLimitException();
        if (expires <= clock.GetUtcNow()) throw new SeatUnavailableException();
    }

    internal static async Task<long> CountAsync(NpgsqlConnection connection, NpgsqlTransaction? tx,
        RecordScope scope, CancellationToken ct)
    {
        await using var count = new NpgsqlCommand("""
            SELECT count(*) FROM identity_accounts a JOIN actors p USING (organization_id,workspace_id,id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.enabled
                AND a.deleted_at IS NULL AND p.kind=0
            """, connection, tx);
        PostgresLocalIdentity.Scope(count, scope);
        return (long)(await count.ExecuteScalarAsync(ct))!;
    }
}
