using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using Robotics.Application.Operations;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Email;
using System.Text.Json;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Operations;

public sealed class PostgresOperationalAlerts(NpgsqlDataSource source, OperationalAlertSettings settings,
    EmailOutboxWriter email, PostgresProviderRecovery recovery, TimeProvider clock) : IOperationalAlerts
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Policy(bool Enabled, Guid? RecipientId, Guid Version, DateTimeOffset? CheckedAt,
        DateTimeOffset? NextCheckAt, Guid UpdatedBy, DateTimeOffset UpdatedAt, OperationalAlertLane[] Lanes);

    public async Task<OperationalAlertStatus> ReadAsync(SessionPrincipal actor, CancellationToken ct)
    {
        OperationsAccess.RequireHumanAdministrator(actor);
        await using var connection = await source.OpenConnectionAsync(ct);
        var policy = await ReadPolicy(connection, null, actor.Scope, false, ct);
        var recipient = policy?.RecipientId is {} target
            ? await VerifiedRecipient(connection, null, actor.Scope, target, false, ct) : null;
        return new(settings.Enabled, email.Settings.Enabled, settings.IntervalMinutes, settings.EscalationMinutes,
            policy?.Enabled ?? false, policy?.RecipientId, recipient is not null, policy?.Version, policy?.CheckedAt,
            policy?.NextCheckAt, policy?.UpdatedBy, policy?.UpdatedAt, policy?.Lanes ?? []);
    }

    public async Task<OperationalAlertStatus> ConfigureAsync(SessionPrincipal actor, OperationalAlertRequest request, CancellationToken ct)
    {
        OperationsAccess.RequireHumanAdministrator(actor);
        if (request.Enabled && (!settings.Enabled || !email.Settings.Enabled))
            throw new OperationalAlertUnavailableException();
        var now = clock.GetUtcNow();
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        // Serialize first-time configuration, API edits and worker claims on the same row.
        await using (var create = new NpgsqlCommand("""
            INSERT INTO operational_alert_policies(organization_id,workspace_id,enabled,created_by,created_at,updated_by,updated_at,version)
            VALUES(@org,@work,false,@actor,@now,@actor,@now,@version) ON CONFLICT DO NOTHING
            """, connection, tx))
        {
            Scope(create, actor.Scope);
            create.Parameters.AddWithValue("actor", actor.ActorId);
            create.Parameters.AddWithValue("now", now);
            create.Parameters.AddWithValue("version", Guid.NewGuid());
            var inserted = await create.ExecuteNonQueryAsync(ct) == 1;
            if (inserted != !request.Version.HasValue) throw new RecordVersionConflictException();
        }
        var policy = (await ReadPolicy(connection, tx, actor.Scope, true, ct))!;
        if (request.Version.HasValue && policy.Version != request.Version) throw new RecordVersionConflictException();
        await LockAdministratorAsync(connection, tx, actor, now, ct);
        if (request.Enabled && await VerifiedRecipient(connection, tx, actor.Scope, actor.ActorId, false, ct) is null)
            throw new OperationalAlertRecipientUnavailableException();
        // Changing the recipient preserves the current incident state. Disabling resets the monitor;
        // existing alert events remain in the immutable identity history.
        await using var update = new NpgsqlCommand("""
            UPDATE operational_alert_policies SET enabled=@enabled, recipient_id=@recipient,
                next_check_at=CASE WHEN @enabled THEN @now ELSE NULL END,
                checked_at=CASE WHEN @enabled AND enabled THEN checked_at ELSE NULL END,
                lanes=CASE WHEN @enabled AND enabled THEN lanes ELSE '[]'::jsonb END,
                updated_by=@actor,updated_at=@now,version=@version
            WHERE organization_id=@org AND workspace_id=@work
            """, connection, tx);
        Scope(update, actor.Scope);
        update.Parameters.AddWithValue("enabled", request.Enabled);
        update.Parameters.AddWithValue("recipient", NpgsqlDbType.Uuid, request.Enabled ? actor.ActorId : DBNull.Value);
        update.Parameters.AddWithValue("actor", actor.ActorId);
        update.Parameters.AddWithValue("now", now);
        update.Parameters.AddWithValue("version", Guid.NewGuid());
        await update.ExecuteNonQueryAsync(ct);
        await RecordEvent(connection, tx, actor.Scope, actor.ActorId, actor.Scope.WorkspaceId,
            request.Enabled ? "alerts.enabled" : "alerts.disabled", now, ct);
        await tx.CommitAsync(ct);
        return await ReadAsync(actor, ct);
    }

    // One due workspace per transaction. Locking the row makes concurrent replicas deduplicate
    // both incidents and outbox rows; a failed transaction leaves the same due check retryable.
    public async Task<bool> RunOneAsync(CancellationToken ct)
    {
        if (!settings.Enabled || !email.Settings.Enabled) return false;
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        RecordScope scope;
        await using (var claim = new NpgsqlCommand("""
            SELECT organization_id,workspace_id FROM operational_alert_policies
            WHERE enabled AND next_check_at<=@now ORDER BY next_check_at,organization_id,workspace_id
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """, connection, tx))
        {
            claim.Parameters.AddWithValue("now", now);
            await using var row = await claim.ExecuteReaderAsync(ct);
            if (!await row.ReadAsync(ct)) return false;
            scope = new(row.GetGuid(0), row.GetGuid(1));
        }
        var policy = (await ReadPolicy(connection, tx, scope, false, ct))!;
        var status = await recovery.ReadScopeAsync(scope, ct);
        now = clock.GetUtcNow();
        var recipient = policy.RecipientId is {} target
            ? await VerifiedRecipient(connection, tx, scope, target, true, ct) : null;
        var lanes = new List<OperationalAlertLane>(4);
        foreach (var (category, evidence, attention) in OperationalAlertEvidence.Evaluate(status))
        {
            var lane = policy.Lanes.SingleOrDefault(x => x.Category == category);
            if (attention)
            {
                if (lane?.OpenedAt is null || lane.ClosedAt is not null)
                {
                    lane = new(category, evidence, Guid.NewGuid(), now, null, null, null);
                    await RecordEvent(connection, tx, scope, null, lane.IncidentId, $"alerts.{category}.opened", now, ct);
                }
                else lane = lane with { Evidence = evidence };
                if (recipient is not null && lane.InitialEmailId is null)
                {
                    var id = await Enqueue(connection, tx, scope, policy.RecipientId!.Value, recipient, lane, false, now, ct);
                    lane = lane with { InitialEmailId = id };
                }
                // Only one escalation per incident; never queue it on the initial check.
                else if (recipient is not null && lane.EscalationEmailId is null &&
                    lane.OpenedAt!.Value.AddMinutes(settings.EscalationMinutes) <= now)
                {
                    var id = await Enqueue(connection, tx, scope, policy.RecipientId!.Value, recipient, lane, true, now, ct);
                    lane = lane with { EscalationEmailId = id };
                    await RecordEvent(connection, tx, scope, null, lane.IncidentId, $"alerts.{category}.escalated", now, ct);
                }
            }
            else if (lane?.OpenedAt is not null && lane.ClosedAt is null)
            {
                lane = lane with { Evidence = evidence, ClosedAt = now };
                await RecordEvent(connection, tx, scope, null, lane.IncidentId,
                    $"alerts.{category}." + (evidence == "disabled" ? "disabled" : "cleared"), now, ct);
            }
            else lane = lane is null ? new(category, evidence, null, null, null, null, null) : lane with { Evidence = evidence };
            lanes.Add(lane);
        }
        await using var save = new NpgsqlCommand("""
            UPDATE operational_alert_policies SET checked_at=@now,next_check_at=@next,lanes=@lanes
            WHERE organization_id=@org AND workspace_id=@work
            """, connection, tx);
        Scope(save, scope);
        save.Parameters.AddWithValue("now", now);
        save.Parameters.AddWithValue("next", now.AddMinutes(settings.IntervalMinutes));
        save.Parameters.AddWithValue("lanes", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(lanes, Json));
        await save.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<Guid> Enqueue(NpgsqlConnection connection, NpgsqlTransaction tx, RecordScope scope, Guid target,
        string recipient, OperationalAlertLane lane, bool escalation, DateTimeOffset now, CancellationToken ct)
    {
        var message = new EmailContent(escalation ? "AxonForge operational alert escalation" : "AxonForge operational alert",
            $"Workspace: {scope.WorkspaceId:D}\nIncident: {lane.IncidentId:D}\nCategory: {lane.Category}\nCurrent evidence: {lane.Evidence}\n"
            + "Review Operations in AxonForge. This is advisory only; it is not a safety alarm or proof of equipment status.");
        return (await email.EnqueueOperationalAlertAsync(connection, tx, scope, target, recipient, message, now, ct)).Id;
    }

    private static async Task<Policy?> ReadPolicy(NpgsqlConnection connection, NpgsqlTransaction? tx, RecordScope scope,
        bool forUpdate, CancellationToken ct)
    {
        await using var read = new NpgsqlCommand("""
            SELECT enabled,recipient_id,version,checked_at,next_check_at,updated_by,updated_at,lanes
            FROM operational_alert_policies WHERE organization_id=@org AND workspace_id=@work
            """ + (forUpdate ? " FOR UPDATE" : ""), connection, tx);
        Scope(read, scope);
        await using var row = await read.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        return new(row.GetBoolean(0), row.IsDBNull(1) ? null : row.GetGuid(1), row.GetGuid(2),
            row.IsDBNull(3) ? null : row.GetFieldValue<DateTimeOffset>(3),
            row.IsDBNull(4) ? null : row.GetFieldValue<DateTimeOffset>(4),
            row.GetGuid(5), row.GetFieldValue<DateTimeOffset>(6),
            JsonSerializer.Deserialize<OperationalAlertLane[]>(row.GetString(7), Json)!);
    }

    private static async Task<string?> VerifiedRecipient(NpgsqlConnection connection, NpgsqlTransaction? tx, RecordScope scope,
        Guid target, bool forUpdate, CancellationToken ct)
    {
        await using var read = new NpgsqlCommand("""
            SELECT a.verified_email FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@target AND a.enabled
              AND p.kind=0 AND a.deleted_at IS NULL AND a.verified_email IS NOT NULL
              AND 'identity.manage'=ANY(identity_permissions(a.organization_id,a.workspace_id,a.id))
              AND NOT EXISTS(SELECT 1 FROM partner_accounts pa WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=(a.organization_id,a.workspace_id,a.id))
            """ + (forUpdate ? " FOR UPDATE OF a" : ""), connection, tx);
        Scope(read, scope);
        read.Parameters.AddWithValue("target", target);
        return await read.ExecuteScalarAsync(ct) as string;
    }
}
