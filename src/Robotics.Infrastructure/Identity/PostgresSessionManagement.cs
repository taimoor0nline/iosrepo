using System.Data;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresSessionManagement(NpgsqlDataSource dataSource, TimeProvider clock) : ISessionManagement
{
    private const string HumanAccount = """
        SELECT 1 FROM identity_accounts a
        JOIN actors p ON (p.organization_id,p.workspace_id,p.id)=(a.organization_id,a.workspace_id,a.id)
        WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@user AND p.kind=0
              AND a.enabled AND a.deleted_at IS NULL
        """;

    private const string ActiveForUser = """
        WHERE organization_id=@org AND workspace_id=@work AND account_id=@user
              AND revoked_at IS NULL AND issued_at<=@now AND expires_at>@now
        """;

    public async Task<PageResult<ActiveSession>> ListAsync(SessionPrincipal caller, Guid? userId,
        ListQuery query, SessionSort sort, CancellationToken ct = default)
    {
        var target = SessionAccess.ResolveUser(caller, userId);
        var order = (sort, query.Descending) switch
        {
            (SessionSort.IssuedAt, true) => "issued_at DESC",
            (SessionSort.IssuedAt, false) => "issued_at ASC",
            (SessionSort.ExpiresAt, true) => "expires_at DESC",
            (SessionSort.ExpiresAt, false) => "expires_at ASC",
            _ => throw new ArgumentOutOfRangeException(nameof(sort))
        };
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // Keep the count even when a requested page is empty.
        await using var command = new NpgsqlCommand($"""
            {HumanAccount};
            SELECT count(*) FROM identity_sessions {ActiveForUser};
            SELECT id,issued_at,expires_at FROM identity_sessions {ActiveForUser}
            ORDER BY {order},id LIMIT @limit OFFSET @offset
            """, connection, transaction);
        Scope(command, caller.Scope);
        command.Parameters.AddWithValue("user", target);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        command.Parameters.AddWithValue("limit", query.PageSize);
        command.Parameters.AddWithValue("offset", query.Offset);

        long count;
        var items = new List<ActiveSession>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException();
            await reader.NextResultAsync(ct);
            await reader.ReadAsync(ct);
            count = reader.GetInt64(0);
            await reader.NextResultAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var id = reader.GetGuid(0);
                items.Add(new ActiveSession(id, reader.GetFieldValue<DateTimeOffset>(1),
                    reader.GetFieldValue<DateTimeOffset>(2), id == caller.SessionId));
            }
        }
        await transaction.CommitAsync(ct);
        return new PageResult<ActiveSession>(items, query.Page, query.PageSize, count, count);
    }

    public async Task RevokeAsync(SessionPrincipal caller, Guid sessionId, CancellationToken ct = default)
    {
        var administrator = SessionAccess.MayManageOthers(caller);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        if (administrator)
            await LockAdministratorAsync(connection, transaction, caller, now, ct);
        await using var command = new NpgsqlCommand("""
            UPDATE identity_sessions s SET revoked_at=@now
            FROM actors p
            WHERE s.id=@id AND s.organization_id=@org AND s.workspace_id=@work
              AND (s.account_id=@actor OR @admin) AND s.revoked_at IS NULL AND s.issued_at<=@now AND s.expires_at>@now
              AND (p.organization_id,p.workspace_id,p.id)=(s.organization_id,s.workspace_id,s.account_id) AND p.kind=0
            """, connection, transaction);
        Scope(command, caller.Scope);
        command.Parameters.AddWithValue("id", sessionId);
        command.Parameters.AddWithValue("actor", caller.ActorId);
        command.Parameters.AddWithValue("admin", administrator);
        command.Parameters.AddWithValue("now", now);
        if (await command.ExecuteNonQueryAsync(ct) != 1) throw new KeyNotFoundException();
        await RecordEvent(connection, transaction, caller.Scope, caller.ActorId, sessionId, "session.revoked", now, ct);
        await transaction.CommitAsync(ct);
    }

    public async Task RevokeAllAsync(SessionPrincipal caller, Guid userId, CancellationToken ct = default)
    {
        if (!SessionAccess.MayManageOthers(caller)) throw new UnauthorizedAccessException();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        await LockAdministratorAsync(connection, transaction, caller, now, ct);

        // Sign-in locks the same account. Any login committed before we acquire it must be revoked too.
        await using (var account = new NpgsqlCommand(HumanAccount + " FOR UPDATE OF a", connection, transaction))
        {
            Scope(account, caller.Scope);
            account.Parameters.AddWithValue("user", userId);
            if (await account.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
        }
        now = clock.GetUtcNow();
        await using var command = new NpgsqlCommand("UPDATE identity_sessions SET revoked_at=@now " + ActiveForUser, connection, transaction);
        Scope(command, caller.Scope);
        command.Parameters.AddWithValue("user", userId);
        command.Parameters.AddWithValue("now", now);
        if (await command.ExecuteNonQueryAsync(ct) > 0)
            await RecordEvent(connection, transaction, caller.Scope, caller.ActorId, userId, "sessions.revoked", now, ct);
        await transaction.CommitAsync(ct);
    }
}
