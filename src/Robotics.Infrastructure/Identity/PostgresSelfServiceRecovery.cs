using Npgsql;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Email;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresSelfServiceRecovery(NpgsqlDataSource source, EmailOutboxWriter email, TimeProvider clock) : ISelfServiceRecovery
{
    public async Task RequestAsync(string? username, CancellationToken ct)
    {
        if (!email.SelfServiceRecoveryEnabled) return;
        string normalized;
        try { normalized=CredentialProtection.NormalizeUsername(username); }
        catch (ArgumentException) { return; }
        await using var connection=await source.OpenConnectionAsync(ct);
        await using var tx=await connection.BeginTransactionAsync(ct);
        var now=clock.GetUtcNow();
        // A generic response covers unknown, disabled, privileged and unverified accounts.
        // Do not replace a still-valid token or issue recovery to an administrator.
        await using var find=new NpgsqlCommand("""
            SELECT a.organization_id,a.workspace_id,a.id,a.verified_email
            FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
            WHERE a.username=@username AND a.enabled AND a.deleted_at IS NULL AND p.kind=0
              AND a.verified_email IS NOT NULL
              AND (a.recovery_expires_at IS NULL OR a.recovery_expires_at<=@now)
            FOR UPDATE OF a
            """,connection,tx);
        find.Parameters.AddWithValue("username",normalized);
        find.Parameters.AddWithValue("now",now);
        RecordScope scope; Guid target; string recipient;
        await using(var row=await find.ExecuteReaderAsync(ct))
        {
            if(!await row.ReadAsync(ct))return;
            scope=new(row.GetGuid(0),row.GetGuid(1));target=row.GetGuid(2);recipient=row.GetString(3);
        }
        // A role promotion may have committed while waiting for the account lock. Read grants
        // in a fresh statement so a new administrator cannot receive a self-service credential.
        await using var restricted = new NpgsqlCommand("""
            SELECT @manage=ANY(identity_permissions(@org,@work,@id)) OR EXISTS (
                SELECT 1 FROM email_outbox WHERE organization_id=@org AND workspace_id=@work AND target_id=@id
                  AND template='recovery' AND created_at>@since)
            """, connection, tx);
        Scope(restricted, scope);
        restricted.Parameters.AddWithValue("id", target);
        restricted.Parameters.AddWithValue("manage", Permissions.IdentityManage);
        restricted.Parameters.AddWithValue("since", now.AddMinutes(-15));
        if (await restricted.ExecuteScalarAsync(ct) is not false) return;
        var (token,digest)=CredentialProtection.NewToken();
        var expires=now.AddMinutes(15);
        await using var update=new NpgsqlCommand("""
            UPDATE identity_accounts SET recovery_hash=@digest,recovery_expires_at=@expires
            WHERE organization_id=@org AND workspace_id=@work AND id=@id
            """,connection,tx);
        Scope(update,scope);update.Parameters.AddWithValue("id",target);update.Parameters.AddWithValue("digest",digest);update.Parameters.AddWithValue("expires",expires);
        await update.ExecuteNonQueryAsync(ct);
        await RecordEvent(connection,tx,scope,null,target,"recovery.public-request",now,ct);
        await email.EnqueuePublicRecoveryAsync(connection,tx,scope,target,recipient,EmailTemplates.Recovery(token,expires),now,expires,digest,ct);
        await tx.CommitAsync(ct);
    }
}
