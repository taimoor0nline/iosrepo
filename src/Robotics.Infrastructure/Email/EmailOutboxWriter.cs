using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Email;

public sealed class EmailOutboxWriter(SmtpSettings settings, EmailPayloadProtection protection)
{
    public EmailSettings Settings => new(settings.Enabled, settings.Enabled ? settings.Sender : null);
    public async Task<EmailReceipt> EnqueueAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        SessionPrincipal actor, Guid target, string recipient, string template, EmailContent content,
        DateTimeOffset now, DateTimeOffset expires, byte[]? recoveryHash, CancellationToken ct)
    {
        if (!settings.Enabled) throw new EmailUnavailableException();
        var id = Guid.NewGuid();
        await using var command = new NpgsqlCommand("""
            INSERT INTO email_outbox(organization_id,workspace_id,id,target_id,recipient,template,payload,recovery_hash,
              expires_at,status,next_attempt_at,created_by,created_at,updated_by,updated_at,version)
            VALUES(@org,@work,@id,@target,@recipient,@template,@payload,@hash,@expires,'queued',@now,@actor,@now,@actor,@now,@version)
            """, connection, tx);
        Scope(command, actor.Scope);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("target", target);
        command.Parameters.AddWithValue("recipient", recipient);
        command.Parameters.AddWithValue("template", template);
        command.Parameters.AddWithValue("payload", protection.Encrypt(id, content));
        command.Parameters.AddWithValue("hash", NpgsqlDbType.Bytea, (object?)recoveryHash ?? DBNull.Value);
        command.Parameters.AddWithValue("expires", expires);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("actor", actor.ActorId);
        command.Parameters.AddWithValue("version", Guid.NewGuid());
        await command.ExecuteNonQueryAsync(ct);
        await RecordEvent(connection, tx, actor.Scope, actor.ActorId, id, "email.queued", now, ct);
        return new EmailReceipt(id);
    }
}
