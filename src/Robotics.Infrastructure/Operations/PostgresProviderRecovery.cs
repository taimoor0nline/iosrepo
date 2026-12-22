using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Application.Operations;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Operations;

// Use current scoped provider contracts and real receipt/retention evidence.
// No workspace sees the global scheduler token, cursor or other tenants.
public sealed class PostgresProviderRecovery(NpgsqlDataSource source, AuditExportSettings audit,
    CommercialSettings settings, ICommercialStatus commercial, ICommercialUsageDelivery delivery,
    ISimvoraCatalog simvora, TimeProvider clock) : IProviderRecovery
{
    public async Task<ProviderRecoveryStatus> ReadAsync(SessionPrincipal actor, CancellationToken ct)
    {
        OperationsAccess.RequireHumanAdministrator(actor);
        return await ReadScopeAsync(actor.Scope, ct);
    }

    internal async Task<ProviderRecoveryStatus> ReadScopeAsync(RecordScope scope, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var coreCheck = CoreAsync(scope, ct);
        var simCheck = SimvoraAsync(scope, ct);
        var usageCheck = UsageAsync(scope, now, ct);
        var retentionCheck = RetentionAsync(scope, now, ct);
        await Task.WhenAll(coreCheck, simCheck, usageCheck, retentionCheck);
        return new(clock.GetUtcNow(), audit.Enabled, await coreCheck, await simCheck, await usageCheck, await retentionCheck);
    }

    private static CancellationTokenSource Deadline(CancellationToken ct)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        return deadline;
    }
    private async Task<ProviderStatus> CoreAsync(RecordScope scope, CancellationToken ct)
    {
        using var deadline = Deadline(ct);
        try
        {
            var status = await commercial.ReadAsync(scope, deadline.Token);
            return new(status.State, status.VerifiedAt, status.ExpiresAt);
        }
        catch (Exception e) when (Unavailable(e, ct)) { return new("unavailable", null, null); }
    }
    private async Task<SimulationStatus> SimvoraAsync(RecordScope scope, CancellationToken ct)
    {
        using var deadline = Deadline(ct);
        try { return new((await simvora.CapabilitiesAsync(scope, deadline.Token)).State); }
        catch (SimvoraThrottledException) { return new("throttled"); }
        catch (Exception e) when (e is SimvoraUnavailableException or SimvoraProtocolException || Unavailable(e, ct))
        { return new("unavailable"); }
    }

    private async Task<UsageRecoveryStatus> UsageAsync(RecordScope scope, DateTimeOffset now, CancellationToken ct)
    {
        using var deadline = Deadline(ct);
        try
        {
            var token = deadline.Token;
            var status = await delivery.ReadAsync(scope, token);
            var mapping = settings.For(scope);
            if (status.State != "enabled" || mapping is null)
                return new(status.State, status.Pending, status.Accepted, status.Expired, status.MappingConflict,
                    null, null, null, status.State);
            // lastFailedPendingAt is a still-unaccepted receipt last tried >=60s
            // ago; it does not infer a provider error if a request is in flight.
            await using var cmd = source.CreateCommand("""
                SELECT max(d.last_attempt_at), max(d.accepted_at),
                       max(d.last_attempt_at) FILTER (WHERE d.accepted_at IS NULL
                         AND u.generated_at>=@now-interval '7 days'+interval '1 minute'
                         AND d.last_attempt_at<=@now-interval '1 minute')
                FROM simulation_capture_usage u JOIN capture_usage_delivery d ON d.event_id=u.id
                WHERE u.organization_id=@org AND u.workspace_id=@work AND u.source_kind='measured'
                  AND u.generated_at>=@start AND d.tenant_id=@tenant AND d.metric_code=@metric
                """);
            BindScope(cmd, scope);
            cmd.Parameters.AddWithValue("start", settings.UsageStartUtc!.Value);
            cmd.Parameters.AddWithValue("tenant", mapping.TenantId);
            cmd.Parameters.AddWithValue("metric", settings.UsageMetricCode!);
            cmd.Parameters.AddWithValue("now", now);
            await using var rows = await cmd.ExecuteReaderAsync(token);
            await rows.ReadAsync(token);
            var attempt = Time(rows, 0);
            var accepted = Time(rows, 1);
            var unaccepted = Time(rows, 2);
            var attention = status.MappingConflict > 0 ? "mapping-review" : status.Expired > 0 ? "expired" :
                unaccepted.HasValue && status.Pending > 0 ? "retry-pending" : status.Pending > 0 ? "pending" : "none";
            return new(status.State, status.Pending, status.Accepted, status.Expired, status.MappingConflict,
                attempt, accepted, unaccepted, attention);
        }
        catch (Exception e) when (Unavailable(e, ct))
        { return new("unavailable", null, null, null, null, null, null, null, "unavailable"); }
    }
    private async Task<RetentionRecoveryStatus> RetentionAsync(RecordScope scope, DateTimeOffset now, CancellationToken ct)
    {
        using var deadline = Deadline(ct);
        try
        {
            await using var cmd = source.CreateCommand("""
                SELECT max(r.run_at), count(*) FILTER (WHERE t.schedule_enabled AND t.enabled AND NOT t.evidence_hold),
                    count(*) FILTER (WHERE t.schedule_enabled AND t.enabled AND NOT t.evidence_hold
                        AND t.next_scheduled_at < @now-interval '5 minutes')
                FROM telemetry_retention t LEFT JOIN LATERAL (
                    SELECT run_at FROM retention_schedule_runs WHERE policy_id=t.id ORDER BY run_at DESC LIMIT 1
                ) r ON true
                WHERE t.organization_id=@org AND t.workspace_id=@work
                """);
            BindScope(cmd, scope);
            cmd.Parameters.AddWithValue("now", now);
            await using var rows = await cmd.ExecuteReaderAsync(deadline.Token);
            await rows.ReadAsync(deadline.Token);
            return new(Time(rows, 0), rows.GetInt64(2) > 0 ? "overdue" : rows.GetInt64(1) == 0 ? "disabled" : "none");
        }
        catch (Exception e) when (Unavailable(e, ct)) { return new(null, "unavailable"); }
    }

    private static void BindScope(NpgsqlCommand cmd, RecordScope scope)
    {
        cmd.CommandTimeout = 5;
        cmd.Parameters.AddWithValue("org", scope.OrganizationId);
        cmd.Parameters.AddWithValue("work", scope.WorkspaceId);
    }
    private static DateTimeOffset? Time(NpgsqlDataReader row, int column) =>
        row.IsDBNull(column) ? null : row.GetFieldValue<DateTimeOffset>(column);
    private static bool Unavailable(Exception e, CancellationToken ct) =>
        e is NpgsqlException or TimeoutException or IOException or HttpRequestException or System.Text.Json.JsonException or
        UnauthorizedAccessException || e is OperationCanceledException && !ct.IsCancellationRequested;
}
