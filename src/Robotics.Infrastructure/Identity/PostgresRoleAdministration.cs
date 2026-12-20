using Npgsql;
using Robotics.Application.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresRoleAdministration(NpgsqlDataSource source, TimeProvider clock) : IRoleAdministration
{
    private readonly IdentityWrite writes = new(source, clock);

    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor, CreateRole request, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var name = IdentityRules.Name(request.Name, 100);
        var grants = IdentityRules.Grants(request.Permissions);
        return writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,
                    updated_by,updated_at,version) VALUES (@org,@work,@id,@name,@grants,@actor,@now,@actor,@now,@next)
                """, connection, tx);
            IdentityWrite.Bind(insert, actor, id, now, next);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("grants", grants);
            await insert.ExecuteNonQueryAsync(ct);
            return "role.created";
        }, ct);
    }

    public Task<SavedIdentity> UpdateAsync(SessionPrincipal actor, Guid id, EditRole request, CancellationToken ct)
    {
        var name = IdentityRules.Name(request.Name, 100);
        var grants = IdentityRules.Grants(request.Permissions);
        return writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            var previous = await RequireRole(connection, tx, actor, id, request.Version, ct);
            if (grants.Contains(Permissions.IdentityManage))
            {
                await using var service = new NpgsqlCommand("""
                    SELECT 1 FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
                    WHERE a.organization_id=@org AND a.workspace_id=@work AND a.role_id=@id AND p.kind=1 LIMIT 1
                    """, connection, tx);
                Scope(service, actor.Scope);
                service.Parameters.AddWithValue("id", id);
                if (await service.ExecuteScalarAsync(ct) is not null) throw new IdentityConflictException();
            }
            await using var update = new NpgsqlCommand("""
                UPDATE identity_roles SET name=@name,permissions=@grants,updated_by=@actor,updated_at=@now,version=@next
                    WHERE organization_id=@org AND workspace_id=@work AND id=@id
                """, connection, tx);
            IdentityWrite.Bind(update, actor, id, now, next);
            update.Parameters.AddWithValue("name", name);
            update.Parameters.AddWithValue("grants", grants);
            await update.ExecuteNonQueryAsync(ct);
            // Re-authenticate after a grant increase. An old reset token must not acquire new privileges.
            if (grants.Except(previous).Any())
            {
                await using var revoke = new NpgsqlCommand("""
                    UPDATE identity_accounts SET recovery_hash=NULL,recovery_expires_at=NULL
                        WHERE organization_id=@org AND workspace_id=@work AND role_id=@id;
                    UPDATE identity_sessions s SET revoked_at=@now FROM identity_accounts a
                        WHERE a.organization_id=@org AND a.workspace_id=@work AND a.role_id=@id
                          AND (s.organization_id,s.workspace_id,s.account_id)=(a.organization_id,a.workspace_id,a.id)
                          AND s.revoked_at IS NULL
                    """, connection, tx);
                IdentityWrite.Bind(revoke, actor, id, now, next);
                await revoke.ExecuteNonQueryAsync(ct);
            }
            return "role.updated";
        }, ct);
    }

    public Task DeleteAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct) =>
        writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            await RequireRole(connection, tx, actor, id, version, ct);
            await using var delete = new NpgsqlCommand("""
                DELETE FROM identity_roles WHERE organization_id=@org AND workspace_id=@work AND id=@id
                """, connection, tx);
            Scope(delete, actor.Scope);
            delete.Parameters.AddWithValue("id", id);
            await delete.ExecuteNonQueryAsync(ct);
            return "role.deleted";
        }, ct);

    private static async Task<string[]> RequireRole(NpgsqlConnection connection, NpgsqlTransaction tx,
        SessionPrincipal actor, Guid id, Guid version, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT version,permissions FROM identity_roles
            WHERE organization_id=@org AND workspace_id=@work AND id=@id FOR UPDATE
            """, connection, tx);
        Scope(command, actor.Scope);
        command.Parameters.AddWithValue("id", id);
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) throw new KeyNotFoundException();
        IdentityWrite.RequireCurrent(version, row.GetGuid(0));
        return row.GetFieldValue<string[]>(1);
    }
}
