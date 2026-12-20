using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Identity;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresLocalIdentity(NpgsqlDataSource dataSource, TimeProvider clock) : ILocalIdentity, IIdentityBootstrap
{
    public async Task BootstrapAsync(RecordScope scope, string username, string displayName, string password,
        CancellationToken ct = default)
    {
        username = CredentialProtection.NormalizeUsername(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        displayName = displayName.Trim();
        if (displayName.Length > 200) throw new ArgumentException("Display name too long.", nameof(displayName));
        var (salt, hash) = CredentialProtection.HashPassword(password);
        var actor = Guid.NewGuid();
        var role = Guid.NewGuid();
        var now = clock.GetUtcNow();

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        // Serialize first-account provisioning so an existing installation cannot be silently bootstrapped again.
        await using (var guard = new NpgsqlCommand("LOCK TABLE identity_accounts IN SHARE ROW EXCLUSIVE MODE", connection, transaction))
            await guard.ExecuteNonQueryAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM identity_accounts)", connection, transaction))
            if ((bool)(await exists.ExecuteScalarAsync(ct))!)
                throw new InvalidOperationException("Local identity has already been bootstrapped.");

        await using var command = new NpgsqlCommand("""
            INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES (@org,@work) ON CONFLICT DO NOTHING;
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name) VALUES (@org,@work,@actor,0,@display);
            INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,updated_by,updated_at,version)
                VALUES (@org,@work,@role,'Administrator',@permissions,@actor,@now,@actor,@now,@role_version);
            INSERT INTO identity_accounts(organization_id,workspace_id,id,username,password_hash,password_salt,role_id,enabled,
                created_by,created_at,updated_by,updated_at,version)
                VALUES (@org,@work,@actor,@username,@hash,@salt,@role,true,@actor,@now,@actor,@now,@account_version);
            """, connection, transaction);
        Scope(command, scope);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("display", displayName);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("permissions", Permissions.All.ToArray());
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("role_version", Guid.NewGuid());
        command.Parameters.AddWithValue("account_version", Guid.NewGuid());
        command.Parameters.AddWithValue("username", username);
        command.Parameters.AddWithValue("hash", hash);
        command.Parameters.AddWithValue("salt", salt);
        await command.ExecuteNonQueryAsync(ct);
        await RecordEvent(connection, transaction, scope, actor, actor, "bootstrap", now, ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<IssuedSession?> SignInAsync(string? username, string? password, CancellationToken ct = default)
    {
        string normalized;
        try { normalized = CredentialProtection.NormalizeUsername(username); }
        catch (ArgumentException) { normalized = ""; }
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        RecordScope? scope = null;
        Guid? actor = null;
        byte[]? salt = null, hash = null;
        bool enabled = false;
        await using (var find = new NpgsqlCommand("""
            SELECT organization_id,workspace_id,id,password_salt,password_hash,enabled
            FROM identity_accounts WHERE username=@username FOR UPDATE
            """, connection, transaction))
        {
            find.Parameters.AddWithValue("username", normalized);
            await using var reader = await find.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                scope = new RecordScope(reader.GetGuid(0), reader.GetGuid(1));
                actor = reader.GetGuid(2);
                salt = reader.GetFieldValue<byte[]>(3);
                hash = reader.GetFieldValue<byte[]>(4);
                enabled = reader.GetBoolean(5);
            }
        }
        var now = clock.GetUtcNow();
        if (!CredentialProtection.Verify(password, salt, hash) || !enabled || scope is null || actor is null)
        {
            await RecordEvent(connection, transaction, scope, null, actor, "login.denied", now, ct);
            await transaction.CommitAsync(ct);
            return null;
        }

        var (token, tokenHash) = CredentialProtection.NewToken();
        var sessionId = Guid.NewGuid();
        var expires = now.AddHours(8);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO identity_sessions(id,organization_id,workspace_id,account_id,token_hash,issued_at,expires_at)
            VALUES (@id,@org,@work,@actor,@hash,@now,@expires)
            """, connection, transaction);
        Scope(insert, scope);
        insert.Parameters.AddWithValue("id", sessionId);
        insert.Parameters.AddWithValue("actor", actor.Value);
        insert.Parameters.AddWithValue("hash", tokenHash);
        insert.Parameters.AddWithValue("now", now);
        insert.Parameters.AddWithValue("expires", expires);
        await insert.ExecuteNonQueryAsync(ct);
        await RecordEvent(connection, transaction, scope, actor, sessionId, "login.succeeded", now, ct);
        await transaction.CommitAsync(ct);
        return new IssuedSession(token, expires);
    }

    public async Task<SessionPrincipal?> AuthenticateAsync(string? token, CancellationToken ct = default)
    {
        var hash = CredentialProtection.TokenHash(token);
        if (hash is null) return null;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT a.id,s.id,a.organization_id,a.workspace_id,p.display_name,r.permissions
            FROM identity_sessions s
            JOIN identity_accounts a ON (a.organization_id,a.workspace_id,a.id)=(s.organization_id,s.workspace_id,s.account_id)
            JOIN actors p ON (p.organization_id,p.workspace_id,p.id)=(a.organization_id,a.workspace_id,a.id)
            JOIN identity_roles r ON (r.organization_id,r.workspace_id,r.id)=(a.organization_id,a.workspace_id,a.role_id)
            WHERE s.token_hash=@hash AND s.revoked_at IS NULL AND s.expires_at>@now AND a.enabled
            """, connection);
        command.Parameters.AddWithValue("hash", hash);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new SessionPrincipal(reader.GetGuid(0), reader.GetGuid(1),
            new RecordScope(reader.GetGuid(2), reader.GetGuid(3)), reader.GetString(4),
            reader.GetFieldValue<string[]>(5).Where(Permissions.All.Contains).ToArray());
    }

    public async Task RevokeAsync(SessionPrincipal principal, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        await using var command = new NpgsqlCommand("""
            UPDATE identity_sessions SET revoked_at=@now WHERE id=@id AND account_id=@actor
            AND organization_id=@org AND workspace_id=@work AND revoked_at IS NULL
            """, connection, transaction);
        Scope(command, principal.Scope);
        command.Parameters.AddWithValue("actor", principal.ActorId);
        command.Parameters.AddWithValue("id", principal.SessionId);
        command.Parameters.AddWithValue("now", now);
        if (await command.ExecuteNonQueryAsync(ct) == 1)
            await RecordEvent(connection, transaction, principal.Scope, principal.ActorId, principal.SessionId, "session.revoked", now, ct);
        await transaction.CommitAsync(ct);
    }

    private static void Scope(NpgsqlCommand command, RecordScope scope)
    {
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("work", scope.WorkspaceId);
    }

    private static async Task RecordEvent(NpgsqlConnection connection, NpgsqlTransaction transaction,
        RecordScope? scope, Guid? actor, Guid? target, string action, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO identity_events(id,organization_id,workspace_id,actor_id,target_id,action,occurred_at,correlation_id)
            VALUES (@id,@org,@work,@actor,@target,@action,@now,@correlation)
            """, connection, transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("org", NpgsqlDbType.Uuid, (object?)scope?.OrganizationId ?? DBNull.Value);
        command.Parameters.AddWithValue("work", NpgsqlDbType.Uuid, (object?)scope?.WorkspaceId ?? DBNull.Value);
        command.Parameters.AddWithValue("actor", NpgsqlDbType.Uuid, (object?)actor ?? DBNull.Value);
        command.Parameters.AddWithValue("target", NpgsqlDbType.Uuid, (object?)target ?? DBNull.Value);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("correlation", Guid.NewGuid());
        await command.ExecuteNonQueryAsync(ct);
    }
}
