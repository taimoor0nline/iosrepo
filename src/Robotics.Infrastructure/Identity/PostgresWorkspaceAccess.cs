using System.Data;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresWorkspaceAccess(NpgsqlDataSource dataSource, TimeProvider clock) : IWorkspaceAccess
{
    private sealed record Account(RecordScope Scope, Guid Id);
    private sealed record Login(Account Home, string Username, Guid Session, DateTimeOffset ExpiresAt, Guid? CurrentLink);

    // Resolve the home login from the authenticated session on the server. Never accept account or scope IDs
    // from the browser. Lock both sessions for a transition so two requests cannot spend the same token twice.
    private static async Task<Login?> Resolve(NpgsqlConnection db, NpgsqlTransaction tx, SessionPrincipal caller,
        DateTimeOffset now, bool forUpdate, CancellationToken ct)
    {
        if (caller.IsService || caller.IsPartner) return null;
        await using var query = new NpgsqlCommand("""
            SELECT h.organization_id,h.workspace_id,h.account_id,a.username,h.id,h.expires_at,s.workspace_link_id
            FROM identity_sessions s
            JOIN identity_sessions h ON h.id=coalesce(s.home_session_id,s.id)
            JOIN identity_accounts a ON (a.organization_id,a.workspace_id,a.id)=(h.organization_id,h.workspace_id,h.account_id)
            WHERE s.id=@session AND (s.organization_id,s.workspace_id,s.account_id)=(@org,@work,@actor)
              AND s.revoked_at IS NULL AND s.issued_at<=@now AND s.expires_at>@now AND NOT s.federated
              AND identity_workspace_allowed(s,@now) AND identity_linkable(h.organization_id,h.workspace_id,h.account_id,@now)
            """ + (forUpdate ? " FOR UPDATE OF h,s" : ""), db, tx);
        Scope(query, caller.Scope);
        query.Parameters.AddWithValue("actor", caller.ActorId);
        query.Parameters.AddWithValue("session", caller.SessionId);
        query.Parameters.AddWithValue("now", now);
        await using var reader = await query.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var home = new Account(new RecordScope(reader.GetGuid(0), reader.GetGuid(1)), reader.GetGuid(2));
        return new Login(home, reader.GetString(3), reader.GetGuid(4), reader.GetFieldValue<DateTimeOffset>(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6));
    }

    public async Task<WorkspaceAccessList> ListAsync(SessionPrincipal caller, CancellationToken ct = default)
    {
        await using var db = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var login = await Resolve(db, tx, caller, now, false, ct);
        if (login is null) return new WorkspaceAccessList(false, []);
        await using var query = new NpgsqlCommand("""
            WITH memberships(id,organization_id,workspace_id,account_id,home) AS (
                SELECT @work,@org,@work,@actor,true
                UNION ALL
                SELECT id,target_org,target_workspace,target_account,false FROM identity_workspace_links
                WHERE (home_org,home_workspace,home_account)=(@org,@work,@actor) AND revoked_at IS NULL
            )
            SELECT m.id,o.name,w.name,a.username,m.home FROM memberships m
            JOIN organization_catalog o ON o.id=m.organization_id
            JOIN workspace_catalog w USING (organization_id,workspace_id)
            JOIN identity_accounts a ON (a.organization_id,a.workspace_id,a.id)=(m.organization_id,m.workspace_id,m.account_id)
            WHERE m.home OR identity_linkable(m.organization_id,m.workspace_id,m.account_id,@now)
            ORDER BY m.home DESC,o.name,w.name,m.id
            """, db, tx);
        BindHome(query, login);
        query.Parameters.AddWithValue("now", now);
        var items = new List<WorkspaceAccessItem>();
        var current = login.CurrentLink ?? login.Home.Scope.WorkspaceId;
        await using var reader = await query.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetGuid(0);
            items.Add(new WorkspaceAccessItem(id, reader.GetString(1), reader.GetString(2), reader.GetString(3),
                current == id, reader.GetBoolean(4)));
        }
        return new WorkspaceAccessList(login.CurrentLink is null, items);
    }

    public async Task LinkAsync(SessionPrincipal caller, LinkWorkspaceRequest request, CancellationToken ct = default)
    {
        await using var db = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var login = await Resolve(db, tx, caller, now, false, ct);
        if (login is null || login.CurrentLink is not null) throw new UnauthorizedAccessException();

        // Take account locks in a consistent order even when two people make reciprocal link requests.
        await using (var accounts = new NpgsqlCommand("""
            SELECT FROM identity_accounts WHERE username IN (@home,@target) ORDER BY username FOR UPDATE
            """, db, tx))
        {
            accounts.Parameters.AddWithValue("home", login.Username);
            accounts.Parameters.AddWithValue("target", CredentialProtection.NormalizeUsername(request.Username));
            await accounts.ExecuteNonQueryAsync(ct);
        }
        var home = await VerifyCredentialsAsync(db, tx, login.Username, request.CurrentPassword, now, ct);
        var other = home == (login.Home.Scope, login.Home.Id)
            ? await VerifyCredentialsAsync(db, tx, request.Username, request.Password, now, ct) : null;
        if (other is null)
        {
            await tx.CommitAsync(ct);
            throw new ArgumentException("Unable to verify the workspace credentials.");
        }
        if (await Resolve(db, tx, caller, clock.GetUtcNow(), true, ct) != login)
            throw new UnauthorizedAccessException();
        var target = new Account(other.Value.Scope, other.Value.Actor);
        if (target.Scope == login.Home.Scope) throw new IdentityConflictException();
        var id = Guid.NewGuid();
        await using var insert = new NpgsqlCommand("""
            INSERT INTO identity_workspace_links(id,home_org,home_workspace,home_account,target_org,target_workspace,target_account,created_at)
            SELECT @id,@org,@work,@actor,@other_org,@other_work,@other_actor,@now
            WHERE identity_linkable(@other_org,@other_work,@other_actor,@now)
            """, db, tx);
        BindHome(insert, login);
        insert.Parameters.AddWithValue("other_org", target.Scope.OrganizationId);
        insert.Parameters.AddWithValue("other_work", target.Scope.WorkspaceId);
        insert.Parameters.AddWithValue("other_actor", target.Id);
        insert.Parameters.AddWithValue("id", id);
        insert.Parameters.AddWithValue("now", now);
        if (await insert.ExecuteNonQueryAsync(ct) != 1) throw new UnauthorizedAccessException();
        await RecordEvent(db, tx, caller.Scope, caller.ActorId, id, "workspace.linked", now, ct);
        await RecordEvent(db, tx, target.Scope, target.Id, id, "workspace.linked", now, ct);
        await tx.CommitAsync(ct);
    }

    public async Task UnlinkAsync(SessionPrincipal caller, Guid id, CancellationToken ct = default)
    {
        await using var db = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var login = await Resolve(db, tx, caller, now, true, ct);
        if (login is null || login.CurrentLink is not null) throw new UnauthorizedAccessException();
        await using var revoke = new NpgsqlCommand("""
            UPDATE identity_workspace_links SET revoked_at=@now
            WHERE id=@id AND (home_org,home_workspace,home_account)=(@org,@work,@actor) AND revoked_at IS NULL
            RETURNING target_org,target_workspace,target_account
            """, db, tx);
        BindHome(revoke, login);
        revoke.Parameters.AddWithValue("id", id);
        revoke.Parameters.AddWithValue("now", now);
        Account target;
        await using (var reader = await revoke.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException();
            target = new Account(new RecordScope(reader.GetGuid(0), reader.GetGuid(1)), reader.GetGuid(2));
        }
        await RecordEvent(db, tx, caller.Scope, caller.ActorId, id, "workspace.unlinked", now, ct);
        await RecordEvent(db, tx, target.Scope, null, id, "workspace.unlinked", now, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IssuedSession> SwitchAsync(SessionPrincipal caller, Guid id, CancellationToken ct = default)
    {
        await using var db = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var login = await Resolve(db, tx, caller, now, true, ct) ?? throw new UnauthorizedAccessException();
        if (id == (login.CurrentLink ?? login.Home.Scope.WorkspaceId)) throw new IdentityConflictException();
        var returning = id == login.Home.Scope.WorkspaceId;
        var destination = returning ? login.Home : await LookupTarget(db, tx, login, id, now, ct);

        // Park the home login under an unissued token while away. Keep the original expiry and session ID
        // so a revocation from the home workspace still terminates access while using another organization.
        var (token, hash) = CredentialProtection.NewToken();
        await using var rotate = new NpgsqlCommand("""
            -- Detach the previous session before assigning its successor. A logout while suspended
            -- would otherwise also revoke the original login.
            UPDATE identity_sessions SET token_hash=@hash,suspended=false WHERE id=@root AND revoked_at IS NULL;
            UPDATE identity_sessions SET revoked_at=@now WHERE home_session_id=@root AND revoked_at IS NULL;
            UPDATE identity_sessions SET suspended=true WHERE @away AND id=@root AND revoked_at IS NULL;
            """, db, tx);
        rotate.Parameters.AddWithValue("root", login.Session);
        rotate.Parameters.AddWithValue("hash", returning ? hash : CredentialProtection.NewToken().Hash);
        rotate.Parameters.AddWithValue("away", !returning);
        rotate.Parameters.AddWithValue("now", now);
        await rotate.ExecuteNonQueryAsync(ct);
        var issued = login.Session;
        if (!returning)
        {
            issued = Guid.NewGuid();
            await using var enter = new NpgsqlCommand("""
                INSERT INTO identity_sessions(id,organization_id,workspace_id,account_id,token_hash,issued_at,expires_at,
                    home_session_id,workspace_link_id)
                VALUES (@id,@org,@work,@actor,@hash,@now,@expires,@root,@link)
                """, db, tx);
            Scope(enter, destination.Scope);
            enter.Parameters.AddWithValue("id", issued);
            enter.Parameters.AddWithValue("actor", destination.Id);
            enter.Parameters.AddWithValue("hash", hash);
            enter.Parameters.AddWithValue("now", now);
            enter.Parameters.AddWithValue("expires", login.ExpiresAt);
            enter.Parameters.AddWithValue("root", login.Session);
            enter.Parameters.AddWithValue("link", id);
            await enter.ExecuteNonQueryAsync(ct);
        }
        await RecordEvent(db, tx, caller.Scope, caller.ActorId, caller.SessionId, "workspace.exited", now, ct);
        await RecordEvent(db, tx, destination.Scope, destination.Id, issued, "workspace.entered", now, ct);
        await tx.CommitAsync(ct);
        return new IssuedSession(token, login.ExpiresAt);
    }

    private static async Task<Account> LookupTarget(NpgsqlConnection db, NpgsqlTransaction tx, Login login,
        Guid id, DateTimeOffset now, CancellationToken ct)
    {
        await using var query = new NpgsqlCommand("""
            SELECT target_org,target_workspace,target_account,identity_linkable(target_org,target_workspace,target_account,@now)
            FROM identity_workspace_links
            WHERE id=@id AND (home_org,home_workspace,home_account)=(@org,@work,@actor) AND revoked_at IS NULL
            FOR UPDATE
            """, db, tx);
        BindHome(query, login);
        query.Parameters.AddWithValue("id", id);
        query.Parameters.AddWithValue("now", now);
        await using var reader = await query.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException();
        if (!reader.GetBoolean(3)) throw new UnauthorizedAccessException();
        return new Account(new RecordScope(reader.GetGuid(0), reader.GetGuid(1)), reader.GetGuid(2));
    }

    private static void BindHome(NpgsqlCommand command, Login login)
    {
        Scope(command, login.Home.Scope);
        command.Parameters.AddWithValue("actor", login.Home.Id);
    }
}
