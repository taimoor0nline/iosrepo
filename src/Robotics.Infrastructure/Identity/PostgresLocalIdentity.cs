using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Application.Workspaces;
using Robotics.Infrastructure.Workspaces;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresLocalIdentity(NpgsqlDataSource dataSource, TimeProvider clock, WorkspaceSeats? seats = null,
    PlatformProvisioningPolicy? provisioning = null) : ILocalIdentity, IIdentityBootstrap, IWorkspaceProvisioning
{
    public Task BootstrapAsync(RecordScope scope,string username,string displayName,string password,CancellationToken ct=default) =>
        ProvisionCoreAsync(scope,"Organization "+scope.OrganizationId.ToString()[..8],"Workspace "+scope.WorkspaceId.ToString()[..8],
            username,displayName,password,true,ct);

    public Task ProvisionAsync(RecordScope scope,string organizationName,string workspaceName,string username,string displayName,string password,CancellationToken ct=default) =>
        ProvisionCoreAsync(scope,IdentityRules.Name(organizationName),IdentityRules.Name(workspaceName),username,displayName,password,false,ct);

    internal Task ProvisionManagedAsync(RecordScope scope, string organizationName, CreateWorkspace request,
        PlatformProvision platform, CancellationToken ct) =>
        ProvisionCoreAsync(scope, organizationName, IdentityRules.Name(request.WorkspaceName), request.Username,
            IdentityRules.Name(request.DisplayName), request.Password, false, ct, platform);

    private async Task ProvisionCoreAsync(RecordScope scope,string organizationName,string workspaceName,string username,string displayName,string password,bool first,CancellationToken ct,
        PlatformProvision? platform = null)
    {
        username = CredentialProtection.NormalizeUsername(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        displayName = displayName.Trim();
        if (displayName.Length > 200) throw new ArgumentException("Display name too long.", nameof(displayName));
        var (salt, hash) = CredentialProtection.HashPassword(password);
        var actor = Guid.NewGuid();
        var role = Guid.NewGuid();
        // CLI provisioning on integrated hosts must verify the same tenant and plan as the web directory.
        var entitlementExpiry = platform?.EntitlementExpiresAt;
        if (!first && platform is null && provisioning?.Integrated == true)
            entitlementExpiry = (await provisioning.ResolveAsync(true, scope.OrganizationId, scope.WorkspaceId, ct)).ExpiresAt;
        var seatExpiry = seats is null ? null : await seats.RequireInitialSeatAsync(scope, ct);
        var now = clock.GetUtcNow();

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (platform is not null)
            await platform.PrepareAsync(connection, transaction, scope, organizationName, now, ct);
        else
        {
            // Serialize first-account provisioning so an existing installation cannot be silently bootstrapped again.
            await using (var guard = new NpgsqlCommand("LOCK TABLE identity_accounts IN SHARE ROW EXCLUSIVE MODE", connection, transaction))
                await guard.ExecuteNonQueryAsync(ct);
            await using (var exists = new NpgsqlCommand("""
                SELECT EXISTS(SELECT 1 FROM identity_accounts WHERE @first OR (organization_id=@org AND workspace_id=@work))
                """, connection, transaction))
            {
                Scope(exists,scope);
                exists.Parameters.AddWithValue("first",first);
                if ((bool)(await exists.ExecuteScalarAsync(ct))!)
                    throw new InvalidOperationException("Local identity has already been bootstrapped for this scope.");
            }
            await using var catalog = new NpgsqlCommand("""
                INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES (@org,@work) ON CONFLICT DO NOTHING;
                INSERT INTO organization_catalog(id,name,created_at,updated_at,version)
                    VALUES (@org,@org_name,@now,@now,gen_random_uuid()) ON CONFLICT DO NOTHING;
                """, connection, transaction);
            Scope(catalog, scope);
            catalog.Parameters.AddWithValue("org_name", organizationName);
            catalog.Parameters.AddWithValue("now", now);
            await catalog.ExecuteNonQueryAsync(ct);
        }

        if (seatExpiry <= clock.GetUtcNow()) throw new SeatUnavailableException();
        await using var command = new NpgsqlCommand("""
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name) VALUES (@org,@work,@actor,0,@display);
            INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,updated_by,updated_at,version)
                VALUES (@org,@work,@role,'Administrator',@permissions,@actor,@now,@actor,@now,@role_version);
            INSERT INTO identity_accounts(organization_id,workspace_id,id,username,password_hash,password_salt,role_id,enabled,
                created_by,created_at,updated_by,updated_at,version)
                VALUES (@org,@work,@actor,@username,@hash,@salt,@role,true,@actor,@now,@actor,@now,@account_version);
            INSERT INTO workspace_catalog(organization_id,workspace_id,name,created_by,updated_by,created_at,updated_at,version)
                VALUES (@org,@work,@work_name,@actor,@actor,@now,@now,gen_random_uuid())
                ON CONFLICT (organization_id,workspace_id) DO UPDATE SET name=EXCLUDED.name,created_by=EXCLUDED.created_by,
                    updated_by=EXCLUDED.updated_by,updated_at=EXCLUDED.updated_at,version=EXCLUDED.version;
            """, connection, transaction);
        Scope(command, scope);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("work_name", workspaceName);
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
        await RecordEvent(connection, transaction, scope, actor, actor, first ? "bootstrap" : "workspace.provisioned", now, ct);
        // Contending allocations can wait on unique indexes. Roll back if the entitlement elapsed during that wait.
        if (seatExpiry <= clock.GetUtcNow()) throw new SeatUnavailableException();
        if (entitlementExpiry <= clock.GetUtcNow()) throw new CommercialProvisioningException();
        await transaction.CommitAsync(ct);
    }

    // Caller commits failed attempts as well. Linking must use the identical lockout and audit policy as sign-in.
    internal static async Task<(RecordScope Scope, Guid Actor)?> VerifyCredentialsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string? username, string? password,
        DateTimeOffset now, CancellationToken ct)
    {
        string normalized;
        try { normalized = CredentialProtection.NormalizeUsername(username); }
        catch (ArgumentException) { normalized = ""; }
        RecordScope? scope = null;
        Guid? actor = null;
        byte[]? salt = null, hash = null;
        bool enabled = false;
        int failures = 0;
        DateTimeOffset? lockedUntil = null;
        await using (var find = new NpgsqlCommand("""
            SELECT a.organization_id,a.workspace_id,a.id,a.password_salt,a.password_hash,a.enabled,
                   a.failed_attempts,a.locked_until
            FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
            WHERE a.username=@username AND p.kind=0 AND a.deleted_at IS NULL AND a.password_hash IS NOT NULL
            FOR UPDATE OF a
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
                failures = reader.GetInt32(6);
                lockedUntil = reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7);
            }
        }
        var correct = CredentialProtection.Verify(password, salt, hash);
        if (scope is not null && actor.HasValue && enabled && !(lockedUntil > now))
        {
            // The locked account row serializes attempts across API instances.
            var count = correct ? 0 : (lockedUntil.HasValue ? 1 : failures + 1);
            await using var track = new NpgsqlCommand("""
                UPDATE identity_accounts SET failed_attempts=@count,locked_until=@until
                WHERE organization_id=@org AND workspace_id=@work AND id=@actor
                """, connection, transaction);
            Scope(track, scope);
            track.Parameters.AddWithValue("actor", actor.Value);
            track.Parameters.AddWithValue("count", count);
            track.Parameters.AddWithValue("until", NpgsqlDbType.TimestampTz, count >= 5 ? (object)now.AddMinutes(15) : DBNull.Value);
            await track.ExecuteNonQueryAsync(ct);
            if (count == 5)
                await RecordEvent(connection, transaction, scope, null, actor, "login.locked", now, ct);
        }
        if (!correct || !enabled || lockedUntil > now || scope is null || actor is null)
        {
            await RecordEvent(connection, transaction, scope, null, actor, "login.denied", now, ct);
            return null;
        }
        return (scope, actor.Value);
    }

    public async Task<IssuedSession?> SignInAsync(string? username, string? password, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var verified = await VerifyCredentialsAsync(connection, transaction, username, password, now, ct);
        if (verified is null)
        {
            await transaction.CommitAsync(ct);
            return null;
        }
        var (scope, actor) = verified.Value;
        var (token, tokenHash) = CredentialProtection.NewToken();
        var sessionId = Guid.NewGuid();
        var expires = now.AddHours(8);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO identity_sessions(id,organization_id,workspace_id,account_id,token_hash,issued_at,expires_at)
            VALUES (@id,@org,@work,@actor,@hash,@now,@expires)
            """, connection, transaction);
        Scope(insert, scope);
        insert.Parameters.AddWithValue("id", sessionId);
        insert.Parameters.AddWithValue("actor", actor);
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
            SELECT a.id,s.id,a.organization_id,a.workspace_id,p.display_name,identity_permissions(a.organization_id,a.workspace_id,a.id),p.kind,
                   EXISTS(SELECT 1 FROM partner_accounts pa WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=(a.organization_id,a.workspace_id,a.id))
            FROM identity_sessions s
            JOIN identity_accounts a ON (a.organization_id,a.workspace_id,a.id)=(s.organization_id,s.workspace_id,s.account_id)
            JOIN actors p ON (p.organization_id,p.workspace_id,p.id)=(a.organization_id,a.workspace_id,a.id)
            WHERE identity_workspace_allowed(s,@now)
              AND s.token_hash=@hash AND s.revoked_at IS NULL AND s.issued_at<=@now AND s.expires_at>@now AND a.enabled AND a.deleted_at IS NULL
              AND (NOT s.federated OR (p.kind=0 AND NOT ('identity.manage'=ANY(identity_permissions(a.organization_id,a.workspace_id,a.id)))
                AND NOT EXISTS(SELECT 1 FROM partner_accounts pa WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=(a.organization_id,a.workspace_id,a.id))))
            """, connection);
        command.Parameters.AddWithValue("hash", hash);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var service = reader.GetInt32(6) == 1;
        var partner = reader.GetBoolean(7);
        var grants = reader.GetFieldValue<string[]>(5)
            .Where(p => Permissions.All.Contains(p) &&
                (!service || p is Permissions.RegistryRead or Permissions.KinematicsUse) &&
                (!partner || p == Permissions.RegistryRead)).ToArray();
        return new SessionPrincipal(reader.GetGuid(0), reader.GetGuid(1),
            new RecordScope(reader.GetGuid(2), reader.GetGuid(3)), reader.GetString(4),
            grants, service, partner);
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

    internal static Task LockAdministratorAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        SessionPrincipal principal, DateTimeOffset now, CancellationToken ct) =>
        LockPermissionAsync(connection, transaction, principal, Permissions.IdentityManage, now, ct);

    internal static async Task LockPermissionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        SessionPrincipal principal, string permission, DateTimeOffset now, CancellationToken ct)
    {
        string[] required = permission is Permissions.EngineeringManage or Permissions.AdvisoryManage
            ? [permission, Permissions.RegistryRead] : [permission];
        if (principal.IsService || principal.IsPartner || !required.All(principal.HasPermission))
            throw new UnauthorizedAccessException();
        // Separate statements ensure a fresh snapshot after a concurrent administrator commits.
        await using var workspace = new NpgsqlCommand("""
            SELECT 1 FROM workspace_scopes WHERE organization_id=@org AND workspace_id=@work FOR UPDATE
            """, connection, transaction);
        Scope(workspace, principal.Scope);
        if (await workspace.ExecuteScalarAsync(ct) is null) throw new UnauthorizedAccessException();
        await using var check = new NpgsqlCommand("""
            SELECT 1 FROM identity_accounts a
            JOIN actors p USING(organization_id,workspace_id,id)
            JOIN identity_sessions s ON (s.organization_id,s.workspace_id,s.account_id)=(a.organization_id,a.workspace_id,a.id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@actor AND a.enabled
              AND p.kind=0 AND a.deleted_at IS NULL AND @required <@ identity_permissions(a.organization_id,a.workspace_id,a.id)
              AND NOT EXISTS(SELECT 1 FROM partner_accounts pa WHERE (pa.organization_id,pa.workspace_id,pa.account_id)=(a.organization_id,a.workspace_id,a.id))
              AND identity_workspace_allowed(s,@now)
              AND s.id=@session AND s.revoked_at IS NULL AND s.issued_at<=@now AND s.expires_at>@now
            FOR UPDATE OF a,s
            """, connection, transaction);
        Scope(check, principal.Scope);
        check.Parameters.AddWithValue("required", required);
        check.Parameters.AddWithValue("actor", principal.ActorId);
        check.Parameters.AddWithValue("session", principal.SessionId);
        check.Parameters.AddWithValue("now", now);
        if (await check.ExecuteScalarAsync(ct) is null) throw new UnauthorizedAccessException();
    }

    internal static void Scope(NpgsqlCommand command, RecordScope scope)
    {
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("work", scope.WorkspaceId);
    }

    internal static async Task RecordEvent(NpgsqlConnection connection, NpgsqlTransaction transaction,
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
