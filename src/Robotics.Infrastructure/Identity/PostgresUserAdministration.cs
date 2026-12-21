using Npgsql;
using Robotics.Application.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresUserAdministration(NpgsqlDataSource source, TimeProvider clock, WorkspaceSeats seats) : IUserAdministration
{
    private readonly IdentityWrite writes = new(source, clock);

    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor, CreateUser request, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var name = IdentityRules.Name(request.DisplayName);
        var username = CredentialProtection.NormalizeUsername(request.Username);
        var additional = IdentityRules.AdditionalRoles(request.RoleId, request.AdditionalRoleIds);
        var (salt, hash) = CredentialProtection.HashPassword(request.Password);
        return writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            await RequireRoles(connection, tx, actor, request.RoleId, additional, ct);
            await seats.RequireAvailableAsync(connection, tx, actor.Scope, ct);
            await using var insert = new NpgsqlCommand("""
                INSERT INTO actors(organization_id,workspace_id,id,kind,display_name)
                    VALUES (@org,@work,@id,0,@name);
                INSERT INTO identity_accounts(organization_id,workspace_id,id,username,password_hash,password_salt,
                    role_id,enabled,created_by,created_at,updated_by,updated_at,version)
                    VALUES (@org,@work,@id,@username,@hash,@salt,@role,true,@actor,@now,@actor,@now,@next);
                """, connection, tx);
            IdentityWrite.Bind(insert, actor, id, now, next);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("username", username);
            insert.Parameters.AddWithValue("hash", hash);
            insert.Parameters.AddWithValue("salt", salt);
            insert.Parameters.AddWithValue("role", request.RoleId);
            await insert.ExecuteNonQueryAsync(ct);
            if (additional.Length > 0)
                await SetAdditionalRoles(connection, tx, actor, id, additional, now, ct);
            return "user.created";
        }, ct);
    }

    public Task<SavedIdentity> UpdateAsync(SessionPrincipal actor, Guid id, EditUser request, CancellationToken ct)
    {
        if (request.Enabled is null) throw new ArgumentException("Specify account status.", "enabled");
        return ModifyAsync(actor, id, request.Version, IdentityRules.Name(request.DisplayName), request.RoleId,
            request.Enabled.Value, false, false, ct, IdentityRules.AdditionalRoles(request.RoleId, request.AdditionalRoleIds));
    }

    public Task<SavedIdentity> ProfileAsync(SessionPrincipal actor, EditProfile request, CancellationToken ct) =>
        ModifyAsync(actor, actor.ActorId, request.Version, IdentityRules.Name(request.DisplayName), null,
            true, false, true, ct);

    public Task<SavedIdentity> UnlockAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct) =>
        writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            await using var update = new NpgsqlCommand("""
                UPDATE identity_accounts a SET failed_attempts=0,locked_until=NULL,updated_by=@actor,updated_at=@now,version=@next
                FROM actors p WHERE (p.organization_id,p.workspace_id,p.id)=(a.organization_id,a.workspace_id,a.id)
                    AND a.organization_id=@org AND a.workspace_id=@work AND a.id=@id AND p.kind=0
                    AND a.enabled AND a.deleted_at IS NULL AND a.version=@version
                """, connection, tx);
            IdentityWrite.Bind(update, actor, id, now, next);
            update.Parameters.AddWithValue("version", version);
            if (await update.ExecuteNonQueryAsync(ct) != 1) throw new Robotics.Domain.Records.RecordVersionConflictException();
            return "user.unlocked";
        }, ct);

    public Task DeleteAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct) =>
        ModifyAsync(actor, id, version, null, null, false, true, false, ct);

    private Task<SavedIdentity> ModifyAsync(SessionPrincipal actor, Guid id, Guid version, string? name,
        Guid? roleId, bool enabled, bool delete, bool self, CancellationToken ct, Guid[]? additional = null) =>
        writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            bool previouslyEnabled;
            Guid previousRole;
            Guid[] previousAdditional;
            await using (var find = new NpgsqlCommand("""
                SELECT a.enabled,a.role_id,a.version,ARRAY(
                    SELECT ar.role_id FROM identity_account_roles ar
                    WHERE (ar.organization_id,ar.workspace_id,ar.account_id)=(a.organization_id,a.workspace_id,a.id))
                FROM identity_accounts a
                JOIN actors p USING(organization_id,workspace_id,id)
                WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@id AND p.kind=0 AND a.deleted_at IS NULL
                  AND (NOT @self OR (a.enabled AND EXISTS(
                    SELECT 1 FROM identity_sessions s WHERE s.id=@session AND s.revoked_at IS NULL AND s.expires_at>@now
                    AND identity_workspace_allowed(s,@now)
                    AND (s.organization_id,s.workspace_id,s.account_id)=(a.organization_id,a.workspace_id,a.id))))
                FOR UPDATE OF a
                """, connection, tx))
            {
                IdentityWrite.Bind(find, actor, id, now, next);
                find.Parameters.AddWithValue("self", self);
                find.Parameters.AddWithValue("session", actor.SessionId);
                await using var row = await find.ExecuteReaderAsync(ct);
                if (!await row.ReadAsync(ct)) throw new KeyNotFoundException();
                previouslyEnabled = row.GetBoolean(0);
                previousRole = row.GetGuid(1);
                IdentityWrite.RequireCurrent(version, row.GetGuid(2));
                previousAdditional = row.GetFieldValue<Guid[]>(3);
            }

            if (roleId.HasValue) await RequireRoles(connection, tx, actor, roleId.Value, additional!, ct);
            if (enabled && !previouslyEnabled) await seats.RequireAvailableAsync(connection, tx, actor.Scope, ct);
            var additionalChanged = additional is not null && !previousAdditional.ToHashSet().SetEquals(additional);
            var roleChanged = roleId.HasValue && (roleId != previousRole || additionalChanged);
            if (additionalChanged || delete)
                await SetAdditionalRoles(connection, tx, actor, id, additional ?? [], now, ct);
            await using var update = new NpgsqlCommand("""
                UPDATE identity_accounts SET enabled=@enabled,role_id=@role,updated_by=@actor,updated_at=@now,
                    version=@next,recovery_hash=NULL,recovery_expires_at=NULL,
                    deleted_by=CASE WHEN @retire THEN @actor ELSE NULL END,
                    deleted_at=CASE WHEN @retire THEN @now ELSE NULL END,
                    password_salt=CASE WHEN @retire THEN NULL ELSE password_salt END,
                    password_hash=CASE WHEN @retire THEN NULL ELSE password_hash END
                WHERE organization_id=@org AND workspace_id=@work AND id=@id;
                UPDATE actors SET display_name=COALESCE(@name,display_name)
                    WHERE organization_id=@org AND workspace_id=@work AND id=@id;
                UPDATE identity_sessions SET revoked_at=@now WHERE organization_id=@org AND workspace_id=@work
                    AND account_id=@id AND revoked_at IS NULL AND @revoke;
                """, connection, tx);
            IdentityWrite.Bind(update, actor, id, now, next);
            update.Parameters.AddWithValue("enabled", enabled);
            update.Parameters.AddWithValue("role", roleId ?? previousRole);
            update.Parameters.AddWithValue("retire", delete);
            update.Parameters.AddWithValue("name", NpgsqlTypes.NpgsqlDbType.Text, (object?)name ?? DBNull.Value);
            update.Parameters.AddWithValue("revoke", !enabled || roleChanged);
            await update.ExecuteNonQueryAsync(ct);
            if (delete) return "user.deleted";
            if (self) return "profile.updated";
            if (roleChanged && enabled != previouslyEnabled)
                await RecordEvent(connection, tx, actor.Scope, actor.ActorId, id, "user.role-assigned", now, ct);
            if (enabled != previouslyEnabled) return enabled ? "user.enabled" : "user.disabled";
            return roleChanged ? "user.role-assigned" : "user.updated";
        }, ct, ownProfile: self);

    private static async Task RequireRoles(NpgsqlConnection connection, NpgsqlTransaction tx,
        SessionPrincipal actor, Guid roleId, Guid[] additional, CancellationToken ct)
    {
        Guid[] roles = [roleId, ..additional];
        await using var check = new NpgsqlCommand("""
            SELECT count(*) FROM identity_roles WHERE organization_id=@org AND workspace_id=@work AND id=ANY(@roles)
            """, connection, tx);
        Scope(check, actor.Scope);
        check.Parameters.AddWithValue("roles", roles);
        if ((long)(await check.ExecuteScalarAsync(ct))! != roles.Length) throw new KeyNotFoundException();
    }

    private static async Task SetAdditionalRoles(NpgsqlConnection connection, NpgsqlTransaction tx,
        SessionPrincipal actor, Guid id, Guid[] additional, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            DELETE FROM identity_account_roles WHERE organization_id=@org AND workspace_id=@work
                AND account_id=@id AND NOT (role_id=ANY(@roles));
            INSERT INTO identity_account_roles(organization_id,workspace_id,account_id,role_id,created_by,created_at)
                SELECT @org,@work,@id,role,@actor,@now FROM unnest(@roles) role ON CONFLICT DO NOTHING;
            """, connection, tx);
        Scope(command, actor.Scope);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("actor", actor.ActorId);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("roles", additional);
        await command.ExecuteNonQueryAsync(ct);
    }
}
