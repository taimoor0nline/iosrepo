using Npgsql;
using Robotics.Application.Email;
using Robotics.Infrastructure.Email;
using NpgsqlTypes;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresPasswordRecovery(NpgsqlDataSource dataSource, TimeProvider clock, EmailOutboxWriter? email = null)
    : IPasswordRecovery, IOfflinePasswordRecovery, IEmailRecovery
{
    public async Task<IssuedRecovery> IssueAsync(SessionPrincipal administrator, Guid userId, CancellationToken ct = default) =>
        (await IssueCoreAsync(administrator.Scope, administrator, userId, null, false, ct)).Recovery;

    public async Task<IssuedRecovery> IssueOfflineAsync(RecordScope scope, string username, CancellationToken ct = default) =>
        (await IssueCoreAsync(scope, null, null, CredentialProtection.NormalizeUsername(username), false, ct)).Recovery;

    public async Task<EmailReceipt> QueueRecoveryAsync(SessionPrincipal actor, Guid userId, CancellationToken ct)
    {
        if (email?.Settings.Enabled != true) throw new EmailUnavailableException();
        return (await IssueCoreAsync(actor.Scope, actor, userId, null, true, ct)).Receipt!;
    }

    private async Task<(IssuedRecovery Recovery, EmailReceipt? Receipt)> IssueCoreAsync(RecordScope scope, SessionPrincipal? admin, Guid? userId,
        string? offlineUsername, bool sendEmail, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (admin is not null)
        {
            await LockAdministratorAsync(connection, transaction, admin, clock.GetUtcNow(), ct);
            if (userId == admin.ActorId)
            {
                await Denied(connection, transaction, scope, admin.ActorId, userId, "recovery.denied", ct);
                throw new UnauthorizedAccessException();
            }
        }

        // Offline recovery is reserved for a local administrator in the explicitly selected workspace.
        await using var find = new NpgsqlCommand("""
            SELECT a.id,a.version,a.verified_email
            FROM identity_accounts a
            JOIN actors p USING (organization_id,workspace_id,id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.enabled AND p.kind=0
              AND (a.id=@id OR a.username=@username) AND a.deleted_at IS NULL
            FOR UPDATE OF a
            """, connection, transaction);
        Scope(find, scope);
        find.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, (object?)userId ?? DBNull.Value);
        find.Parameters.AddWithValue("username", NpgsqlDbType.Text, (object?)offlineUsername ?? DBNull.Value);
        Guid? target = null;
        Guid version = default;
        string? recipient = null;
        await using (var row = await find.ExecuteReaderAsync(ct))
        {
            if (await row.ReadAsync(ct))
            {
                target = row.GetGuid(0);
                version = row.GetGuid(1);
                recipient = row.IsDBNull(2) ? null : row.GetString(2);
            }
        }
        if (admin is null && target.HasValue)
        {
            // Recheck after locking the account, including concurrent role changes and partner restrictions.
            await using var eligible = new NpgsqlCommand("""
                SELECT @manage=ANY(identity_permissions(@org,@work,@id)) AND NOT EXISTS (
                    SELECT 1 FROM partner_accounts WHERE organization_id=@org AND workspace_id=@work AND account_id=@id)
                """, connection, transaction);
            Scope(eligible, scope);
            eligible.Parameters.AddWithValue("id", target.Value);
            eligible.Parameters.AddWithValue("manage", Permissions.IdentityManage);
            if (await eligible.ExecuteScalarAsync(ct) is not true) target = null;
        }
        if (!target.HasValue)
        {
            await Denied(connection, transaction, scope, admin?.ActorId, null, "recovery.denied", ct);
            throw new KeyNotFoundException();
        }

        var now = clock.GetUtcNow();
        if (sendEmail)
        {
            if (recipient is null) throw new ArgumentException("Verify the recipient before emailing recovery.");
            await using var throttle = new NpgsqlCommand("""
                SELECT 1 FROM email_outbox WHERE organization_id=@org AND workspace_id=@work AND target_id=@id
                    AND template='recovery' AND created_at>@since LIMIT 1
                """, connection, transaction);
            Scope(throttle, scope);
            throttle.Parameters.AddWithValue("id", target.Value);
            throttle.Parameters.AddWithValue("since", now.AddMinutes(-1));
            if (await throttle.ExecuteScalarAsync(ct) is not null) throw new IdentityConflictException();
        }
        var expires = now.AddMinutes(15);
        var (token, digest) = CredentialProtection.NewToken();
        await using var issue = new NpgsqlCommand("""
            UPDATE identity_accounts SET recovery_hash=@digest,recovery_expires_at=@expires
            WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@version AND enabled
            """, connection, transaction);
        Scope(issue, scope);
        issue.Parameters.AddWithValue("id", target.Value);
        issue.Parameters.AddWithValue("version", version);
        issue.Parameters.AddWithValue("digest", digest);
        issue.Parameters.AddWithValue("expires", expires);
        if (await issue.ExecuteNonQueryAsync(ct) != 1) throw new RecordVersionConflictException();
        await RecordEvent(connection, transaction, scope, admin?.ActorId, target,
            admin is null ? "recovery.offline-issued" : "recovery.issued", now, ct);
        var receipt = sendEmail ? await email!.EnqueueAsync(connection, transaction, admin!, target.Value, recipient!,
            "recovery", EmailTemplates.Recovery(token, expires), now, expires, digest, ct) : null;
        await transaction.CommitAsync(ct);
        return (new IssuedRecovery(token, expires), receipt);
    }

    public async Task ChangeAsync(SessionPrincipal principal, ChangePasswordRequest request, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (principal.IsService)
        {
            await Denied(connection, transaction, principal.Scope, principal.ActorId, principal.ActorId, "password.change.denied", ct);
            throw new UnauthorizedAccessException();
        }

        await using var command = new NpgsqlCommand("""
            SELECT a.version,a.password_salt,a.password_hash,s.expires_at
            FROM identity_accounts a
            JOIN actors p USING (organization_id,workspace_id,id)
            JOIN identity_sessions s ON (s.organization_id,s.workspace_id,s.account_id)=(a.organization_id,a.workspace_id,a.id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@id AND a.enabled AND p.kind=0
              AND s.id=@session AND s.revoked_at IS NULL AND identity_workspace_allowed(s,@now)
            FOR UPDATE OF a,s
            """, connection, transaction);
        Scope(command, principal.Scope);
        command.Parameters.AddWithValue("id", principal.ActorId);
        command.Parameters.AddWithValue("session", principal.SessionId);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        Guid? version = null;
        await using (var row = await command.ExecuteReaderAsync(ct))
        {
            if (await row.ReadAsync(ct) && row.GetFieldValue<DateTimeOffset>(3) > clock.GetUtcNow() &&
                CredentialProtection.Verify(request.CurrentPassword, row.GetFieldValue<byte[]>(1), row.GetFieldValue<byte[]>(2)))
                version = row.GetGuid(0);
        }
        if (!version.HasValue)
        {
            await Denied(connection, transaction, principal.Scope, principal.ActorId, principal.ActorId, "password.change.denied", ct);
            throw new ArgumentException("Invalid credentials.");
        }
        await ReplaceAsync(connection, transaction, principal.Scope, principal.ActorId, version.Value,
            request.NewPassword, "password.changed", ct);
    }

    public async Task ResetAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        // PostgreSQL rechecks this predicate after waiting on a competing update to the account row.
        await using var command = new NpgsqlCommand("""
            SELECT a.organization_id,a.workspace_id,a.id,a.version,a.recovery_expires_at
            FROM identity_accounts a JOIN actors p USING (organization_id,workspace_id,id)
            WHERE a.recovery_hash=@digest AND a.enabled AND p.kind=0
            FOR UPDATE OF a
            """, connection, transaction);
        command.Parameters.AddWithValue("digest", NpgsqlDbType.Bytea,
            (object?)CredentialProtection.TokenHash(request.Token) ?? DBNull.Value);
        RecordScope? scope = null;
        Guid? id = null, version = null;
        await using (var row = await command.ExecuteReaderAsync(ct))
        {
            if (await row.ReadAsync(ct))
            {
                scope = new RecordScope(row.GetGuid(0), row.GetGuid(1));
                id = row.GetGuid(2);
                if (!row.IsDBNull(4) && row.GetFieldValue<DateTimeOffset>(4) > clock.GetUtcNow())
                    version = row.GetGuid(3);
            }
        }
        if (scope is null || !id.HasValue || !version.HasValue)
        {
            await Denied(connection, transaction, scope, null, id, "password.reset.denied", ct);
            throw new ArgumentException("Invalid credentials.");
        }
        await ReplaceAsync(connection, transaction, scope, id.Value, version.Value, request.NewPassword, "password.reset", ct);
    }

    private async Task ReplaceAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, RecordScope scope,
        Guid id, Guid version, string? newPassword, string action, CancellationToken ct)
    {
        byte[] salt, hash;
        try { (salt, hash) = CredentialProtection.HashPassword(newPassword ?? string.Empty); }
        catch (ArgumentException)
        {
            var resetting = action == "password.reset";
            await Denied(connection, transaction, scope, resetting ? null : id, id,
                resetting ? "password.reset.denied" : "password.change.denied", ct);
            throw;
        }
        var now = clock.GetUtcNow();
        await using var change = new NpgsqlCommand("""
            UPDATE identity_accounts
            SET password_salt=@salt,password_hash=@hash,recovery_hash=NULL,recovery_expires_at=NULL,
                failed_attempts=0,locked_until=NULL,updated_at=@now,updated_by=@id,version=@next
            WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@version AND enabled
            """, connection, transaction);
        Scope(change, scope);
        change.Parameters.AddWithValue("id", id);
        change.Parameters.AddWithValue("version", version);
        change.Parameters.AddWithValue("next", Guid.NewGuid());
        change.Parameters.AddWithValue("salt", salt);
        change.Parameters.AddWithValue("hash", hash);
        change.Parameters.AddWithValue("now", now);
        if (await change.ExecuteNonQueryAsync(ct) != 1) throw new RecordVersionConflictException();

        await using var revoke = new NpgsqlCommand("""
            UPDATE identity_sessions SET revoked_at=@now
            WHERE organization_id=@org AND workspace_id=@work AND account_id=@id AND revoked_at IS NULL
            """, connection, transaction);
        Scope(revoke, scope);
        revoke.Parameters.AddWithValue("id", id);
        revoke.Parameters.AddWithValue("now", now);
        await revoke.ExecuteNonQueryAsync(ct);
        await RecordEvent(connection, transaction, scope, id, id, action, now, ct);
        await transaction.CommitAsync(ct);
    }

    private async Task Denied(NpgsqlConnection connection, NpgsqlTransaction transaction, RecordScope? scope,
        Guid? actor, Guid? target, string action, CancellationToken ct)
    {
        await RecordEvent(connection, transaction, scope, actor, target, action, clock.GetUtcNow(), ct);
        await transaction.CommitAsync(ct);
    }
}
