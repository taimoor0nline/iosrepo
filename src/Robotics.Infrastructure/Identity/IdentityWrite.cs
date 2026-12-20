using Npgsql;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

// One workspace lock protects privileged account and role edits, including the final administrator check.
internal sealed class IdentityWrite(NpgsqlDataSource source, TimeProvider clock)
{
    public async Task<SavedIdentity> ExecuteAsync(SessionPrincipal actor, Guid id,
        Func<NpgsqlConnection, NpgsqlTransaction, DateTimeOffset, Guid, Task<string>> write,
        CancellationToken ct, bool ownProfile = false)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!ownProfile)
            await LockAdministratorAsync(connection, transaction, actor, clock.GetUtcNow(), ct);
        else if (actor.IsService || actor.ActorId != id)
            throw new UnauthorizedAccessException();

        var now = clock.GetUtcNow();
        var next = Guid.NewGuid();
        var action = await write(connection, transaction, now, next);
        if (!ownProfile)
        {
            await using var guard = new NpgsqlCommand("""
                SELECT 1 FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
                JOIN identity_roles r ON (r.organization_id,r.workspace_id,r.id)=(a.organization_id,a.workspace_id,a.role_id)
                WHERE a.organization_id=@org AND a.workspace_id=@work AND a.enabled AND a.deleted_at IS NULL
                    AND p.kind=0 AND @manage=ANY(r.permissions)
                    AND NOT EXISTS(SELECT 1 FROM partner_accounts pa WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=(a.organization_id,a.workspace_id,a.id)) LIMIT 1
                """, connection, transaction);
            Scope(guard, actor.Scope);
            guard.Parameters.AddWithValue("manage", Permissions.IdentityManage);
            if (await guard.ExecuteScalarAsync(ct) is null) throw new IdentityConflictException();
        }
        await RecordEvent(connection, transaction, actor.Scope, actor.ActorId, id, action, now, ct);
        await transaction.CommitAsync(ct);
        return new SavedIdentity(id, next);
    }

    public static void Bind(NpgsqlCommand command, SessionPrincipal actor, Guid id, DateTimeOffset now, Guid next)
    {
        Scope(command, actor.Scope);
        command.Parameters.AddWithValue("actor", actor.ActorId);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("next", next);
    }

    public static void RequireCurrent(Guid expected, Guid actual)
    {
        if (expected == Guid.Empty) throw new ArgumentException("A version is required.", "version");
        if (expected != actual) throw new RecordVersionConflictException();
    }
}
