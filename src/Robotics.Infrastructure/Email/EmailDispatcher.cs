using Npgsql;
using Robotics.Application.Email;
using Robotics.Application.Operations;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Email;

public sealed class EmailDispatcher(NpgsqlDataSource source, EmailPayloadProtection protection,
    IEmailTransport transport, TimeProvider clock, OperationalAlertSettings? alerts = null)
{
    public async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        await using var select = new NpgsqlCommand("""
            SELECT organization_id,workspace_id,id,recipient,payload,attempts,expires_at,template,target_id,recovery_hash
            FROM email_outbox WHERE status='queued' AND (next_attempt_at<=@now OR expires_at<=@now)
            ORDER BY next_attempt_at,id LIMIT 1 FOR UPDATE SKIP LOCKED
            """, connection, tx);
        select.Parameters.AddWithValue("now", now);
        RecordScope scope;
        Guid id, target;
        string recipient, template;
        byte[] payload;
        byte[]? digest;
        int attempts;
        DateTimeOffset expiry;
        await using (var row = await select.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct)) return false;
            scope = new(row.GetGuid(0),row.GetGuid(1)); id = row.GetGuid(2); recipient = row.GetString(3);
            payload = row.GetFieldValue<byte[]>(4); attempts = row.GetInt32(5); expiry = row.GetFieldValue<DateTimeOffset>(6);
            template = row.GetString(7); target = row.GetGuid(8); digest = row.IsDBNull(9) ? null : row.GetFieldValue<byte[]>(9);
        }
        // Hold the target lock so recipient changes and password resets cannot race the send.
        await using var check = new NpgsqlCommand("""
            SELECT 1 FROM identity_accounts
            WHERE organization_id=@org AND workspace_id=@work AND id=@target AND enabled AND deleted_at IS NULL
              AND verified_email=@recipient AND (NOT @recovery OR (recovery_hash=@digest AND recovery_expires_at>@now))
              AND (NOT @alert OR (
                @alertsEnabled AND 'identity.manage'=ANY(identity_permissions(organization_id,workspace_id,id))
                AND NOT EXISTS(SELECT 1 FROM partner_accounts pa WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=
                    (identity_accounts.organization_id,identity_accounts.workspace_id,identity_accounts.id))
                AND EXISTS(SELECT 1 FROM operational_alert_policies p, jsonb_array_elements(p.lanes) lane
                    WHERE (p.organization_id,p.workspace_id,p.recipient_id)=(identity_accounts.organization_id,identity_accounts.workspace_id,identity_accounts.id)
                      AND p.enabled AND lane->>'closedAt' IS NULL
                      AND (lane->>'initialEmailId'=@message OR lane->>'escalationEmailId'=@message))))
            FOR UPDATE
            """, connection, tx);
        Scope(check, scope);
        check.Parameters.AddWithValue("target", target);
        check.Parameters.AddWithValue("alert", template == "operational-alert");
        check.Parameters.AddWithValue("alertsEnabled", alerts?.Enabled == true);
        check.Parameters.AddWithValue("message", id.ToString("D"));
        check.Parameters.AddWithValue("recipient", recipient);
        check.Parameters.AddWithValue("recovery", template == "recovery");
        check.Parameters.AddWithValue("digest", NpgsqlTypes.NpgsqlDbType.Bytea, (object?)digest ?? DBNull.Value);
        check.Parameters.AddWithValue("now", now);
        var status = "expired";
        if (expiry > now && await check.ExecuteScalarAsync(ct) is not null && expiry > clock.GetUtcNow())
        {
            attempts++;
            try
            {
                await transport.SendAsync(recipient, protection.Decrypt(id, payload), ct);
                status = "sent"; // SMTP accepted the message, not proof of inbox delivery.
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is InvalidDataException or System.Text.Json.JsonException or FormatException)
            {
                // A malformed envelope or address cannot be repaired by retrying.
                // Retire only this message so the next due recipient can proceed.
                status = "failed";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is System.Net.Mail.SmtpException or OperationCanceledException or System.Security.Cryptography.CryptographicException)
            {
                status = attempts >= 5 ? "failed" : "queued";
            }
        }
        now = clock.GetUtcNow();
        await using var update = new NpgsqlCommand("""
            UPDATE email_outbox SET attempts=@attempts,status=@status,
                payload=CASE WHEN @status='queued' THEN payload ELSE NULL END,next_attempt_at=@next,
                updated_at=@now,updated_by=NULL,version=@version
            WHERE organization_id=@org AND workspace_id=@work AND id=@id
            """, connection, tx);
        Scope(update, scope);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("attempts", attempts);
        update.Parameters.AddWithValue("status", status);
        update.Parameters.AddWithValue("next", now.AddSeconds(30 * Math.Pow(2, attempts)));
        update.Parameters.AddWithValue("now", now);
        update.Parameters.AddWithValue("version", Guid.NewGuid());
        await update.ExecuteNonQueryAsync(ct);
        // System dispatch has no human actor. Use NULL, never impersonate the initiating user.
        await RecordEvent(connection, tx, scope, null, id, "email." + status, now, ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
