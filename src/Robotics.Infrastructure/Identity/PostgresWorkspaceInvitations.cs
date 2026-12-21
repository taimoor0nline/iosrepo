using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresWorkspaceInvitations(NpgsqlDataSource source, RegistryDbContext db, TimeProvider clock,
    WorkspaceSeats seats) : IWorkspaceInvitations
{
    private readonly IdentityWrite writes = new(source, clock, Permissions.InvitationManage);

    public async Task<PageResult<InvitationEntry>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct)
    {
        InvitationRules.RequireManager(actor);
        var scoped = db.Database.SqlQuery<InvitationEntry>($"""
            SELECT id AS "Id", version AS "Version", username AS "Username", display_name AS "DisplayName",
                role_id AS "RoleId", role_name AS "RoleName", expires_at AS "ExpiresAt",
                CASE WHEN accepted_by IS NOT NULL THEN 'accepted' WHEN revoked THEN 'revoked'
                    WHEN expires_at <= {clock.GetUtcNow()} THEN 'expired' ELSE 'pending' END AS "Status",
                created_by AS "CreatedBy", created_at AS "CreatedAt", updated_by AS "UpdatedBy", updated_at AS "UpdatedAt"
            FROM identity_invitations
            WHERE organization_id={actor.Scope.OrganizationId} AND workspace_id={actor.Scope.WorkspaceId}
              AND ({actor.HasPermission(Permissions.IdentityManage)} OR created_by={actor.ActorId})
            """);
        var rows = filters.Invitations(scoped);
        var query = filters.Query;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var count = await scoped.LongCountAsync(ct);
        var total = await rows.LongCountAsync(ct);
        var items = await rows.Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(items, query.Page, query.PageSize, total, count);
    }

    public async Task<InvitationOptions> OptionsAsync(SessionPrincipal actor, ListQuery query, CancellationToken ct)
    {
        InvitationRules.RequireManager(actor);
        var (limit, origin, _) = await seats.ReadLimitAsync(actor.Scope, ct);
        var scoped = db.Database.SqlQuery<InvitationRole>($"""
            SELECT id AS "Id", name AS "Name" FROM identity_roles
            WHERE organization_id={actor.Scope.OrganizationId} AND workspace_id={actor.Scope.WorkspaceId}
                AND permissions <@ {InvitationRules.Delegable(actor.Permissions)}
            """);
        var rows = query.Search?.ToLowerInvariant() is { } search
            ? scoped.Where(x => x.Name.ToLower().Contains(search)) : scoped;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var count = await scoped.LongCountAsync(ct);
        var total = await rows.LongCountAsync(ct);
        var items = await rows.OrderBy(x => x.Name).ThenBy(x => x.Id).Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        var used = await WorkspaceSeats.CountAsync((NpgsqlConnection)db.Database.GetDbConnection(),
            (NpgsqlTransaction)tx.GetDbTransaction(), actor.Scope, ct);
        await tx.CommitAsync(ct);
        return new(items, query.Page, query.PageSize, total, count, used, limit, origin);
    }

    // Check effective permissions under the workspace lock at both issuance and redemption.
    private static async Task<(Guid Version, string Name)?> EligibleRoleAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, RecordScope scope, Guid issuer, Guid role, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT version, name, permissions, identity_permissions(@org,@work,@issuer)
            FROM identity_roles
            WHERE organization_id=@org AND workspace_id=@work AND id=@role
                AND identity_linkable(@org,@work,@issuer,@now)
            """, connection, tx);
        Scope(command, scope);
        command.Parameters.AddWithValue("issuer", issuer);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("now", now);
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        var grants = row.GetFieldValue<string[]>(3);
        if (!grants.Contains(Permissions.InvitationManage) ||
            row.GetFieldValue<string[]>(2).Except(InvitationRules.Delegable(grants)).Any()) return null;
        return (row.GetGuid(0), row.GetString(1));
    }

    public async Task<IssuedInvitation> IssueAsync(SessionPrincipal actor, CreateInvitation request, CancellationToken ct)
    {
        InvitationRules.RequireManager(actor);
        var username = CredentialProtection.NormalizeUsername(request.Username);
        var name = IdentityRules.Name(request.DisplayName);
        var (token, digest) = CredentialProtection.NewToken();
        var id = Guid.NewGuid();
        DateTimeOffset expiry = default;
        var saved = await writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            var role = await EligibleRoleAsync(connection, tx, actor.Scope, actor.ActorId, request.RoleId, now, ct)
                ?? throw new UnauthorizedAccessException();
            await seats.RequireAvailableAsync(connection, tx, actor.Scope, ct);
            expiry = now + InvitationRules.Lifetime;
            await using var insert = new NpgsqlCommand("""
                INSERT INTO identity_invitations(organization_id,workspace_id,id,username,display_name,role_id,
                    role_name,role_version,token_hash,expires_at,created_by,created_at,updated_by,updated_at,version)
                SELECT @org,@work,@id,@username,@name,@role,@role_name,@role_version,@hash,@expiry,
                    @actor,@now,@actor,@now,@next
                WHERE NOT EXISTS (SELECT 1 FROM identity_accounts WHERE organization_id=@org
                    AND workspace_id=@work AND username=@username)
                AND NOT EXISTS (SELECT 1 FROM identity_invitations WHERE organization_id=@org
                    AND workspace_id=@work AND username=@username AND token_hash IS NOT NULL AND expires_at>@now)
                """, connection, tx);
            IdentityWrite.Bind(insert, actor, id, now, next);
            insert.Parameters.AddWithValue("username", username);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("role", request.RoleId);
            insert.Parameters.AddWithValue("role_name", role.Name);
            insert.Parameters.AddWithValue("role_version", role.Version);
            insert.Parameters.AddWithValue("hash", digest);
            insert.Parameters.AddWithValue("expiry", expiry);
            if (await insert.ExecuteNonQueryAsync(ct) != 1)
                throw new ArgumentException("Username unavailable.", "username");
            return "invitation.issued";
        }, ct);
        return new(id, saved.Version, token, expiry);
    }

    public Task RevokeAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct) =>
        writes.ExecuteAsync(actor, id, async (connection, tx, now, next) =>
        {
            await using var revoke = new NpgsqlCommand("""
                UPDATE identity_invitations SET revoked=true, token_hash=NULL, updated_by=@actor, updated_at=@now, version=@next
                WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@version
                    AND token_hash IS NOT NULL AND expires_at>@now
                    AND (created_by=@actor OR @admin=ANY(identity_permissions(@org,@work,@actor)))
                """, connection, tx);
            IdentityWrite.Bind(revoke, actor, id, now, next);
            revoke.Parameters.AddWithValue("version", version);
            revoke.Parameters.AddWithValue("admin", Permissions.IdentityManage);
            if (await revoke.ExecuteNonQueryAsync(ct) != 1) throw new RecordVersionConflictException();
            return "invitation.revoked";
        }, ct);

    private static ArgumentException InvalidToken() => new("Invalid invitation.", "token");

    public async Task AcceptAsync(AcceptInvitation request, CancellationToken ct)
    {
        var digest = CredentialProtection.TokenHash(request.Token) ?? throw InvalidToken();
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        // The secret alone identifies the scope. Lock it before reading current invitation and issuer state.
        RecordScope scope;
        await using (var guard = new NpgsqlCommand("""
            SELECT organization_id, workspace_id FROM workspace_scopes w
            JOIN identity_invitations i USING(organization_id,workspace_id)
            WHERE i.token_hash=@hash AND i.expires_at>@now FOR UPDATE OF w
            """, connection, tx))
        {
            guard.Parameters.AddWithValue("hash", digest);
            guard.Parameters.AddWithValue("now", clock.GetUtcNow());
            await using var row = await guard.ExecuteReaderAsync(ct);
            if (!await row.ReadAsync(ct)) throw InvalidToken();
            scope = new(row.GetGuid(0), row.GetGuid(1));
        }
        Guid id, issuer, role, version;
        await using (var find = new NpgsqlCommand("""
            SELECT id, created_by, role_id, role_version FROM identity_invitations
            WHERE organization_id=@org AND workspace_id=@work AND token_hash=@hash AND expires_at>@now FOR UPDATE
            """, connection, tx))
        {
            Scope(find, scope);
            find.Parameters.AddWithValue("hash", digest);
            find.Parameters.AddWithValue("now", clock.GetUtcNow());
            await using var row = await find.ExecuteReaderAsync(ct);
            if (!await row.ReadAsync(ct)) throw InvalidToken();
            (id, issuer, role, version) = (row.GetGuid(0), row.GetGuid(1), row.GetGuid(2), row.GetGuid(3));
        }
        var eligible = await EligibleRoleAsync(connection, tx, scope, issuer, role, clock.GetUtcNow(), ct);
        if (eligible?.Version != version) throw InvalidToken();
        var (salt, hash) = CredentialProtection.HashPassword(request.Password);
        await seats.RequireAvailableAsync(connection, tx, scope, ct);
        var now = clock.GetUtcNow();
        var account = Guid.NewGuid();
        await using var save = new NpgsqlCommand("""
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name)
                SELECT @org,@work,@account,0,display_name FROM identity_invitations
                WHERE organization_id=@org AND workspace_id=@work AND id=@id;
            INSERT INTO identity_accounts(organization_id,workspace_id,id,username,password_hash,password_salt,
                role_id,enabled,created_by,created_at,updated_by,updated_at,version)
                SELECT @org,@work,@account,username,@hash,@salt,role_id,true,created_by,@now,created_by,@now,gen_random_uuid()
                FROM identity_invitations WHERE organization_id=@org AND workspace_id=@work AND id=@id;
            UPDATE identity_invitations SET accepted_by=@account, token_hash=NULL,
                updated_by=@account, updated_at=@now, version=gen_random_uuid()
                WHERE organization_id=@org AND workspace_id=@work AND id=@id AND token_hash=@digest AND expires_at>@now
                RETURNING id
            """, connection, tx);
        Scope(save, scope);
        save.Parameters.AddWithValue("account", account);
        save.Parameters.AddWithValue("id", id);
        save.Parameters.AddWithValue("hash", hash);
        save.Parameters.AddWithValue("salt", salt);
        save.Parameters.AddWithValue("digest", digest);
        save.Parameters.AddWithValue("now", now);
        try
        {
            if (await save.ExecuteScalarAsync(ct) is null) throw InvalidToken();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // A global username collision must never link to or alter an existing user.
            throw InvalidToken();
        }
        await RecordEvent(connection, tx, scope, issuer, account, "user.created", now, ct);
        await RecordEvent(connection, tx, scope, account, id, "invitation.accepted", now, ct);
        await tx.CommitAsync(ct);
    }
}
