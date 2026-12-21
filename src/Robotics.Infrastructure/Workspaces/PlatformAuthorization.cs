using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Workspaces;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Workspaces;

// Workspace roles and recovery belong to the tenant. A platform grant additionally binds
// a direct sign-in to the credential explicitly approved by the installation operator.
internal static class PlatformAuthorization
{
    internal static async Task<bool> MatchesAsync(NpgsqlConnection connection, NpgsqlTransaction? tx,
        SessionPrincipal actor, PlatformAdministrator grant, DateTimeOffset now, CancellationToken ct)
    {
        await using var check = new NpgsqlCommand("""
            SELECT 1 FROM identity_accounts a
            JOIN identity_sessions s ON (s.organization_id,s.workspace_id,s.account_id)=(a.organization_id,a.workspace_id,a.id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@actor
              AND identity_linkable(@org,@work,@actor,@now)
              AND @manage=ANY(identity_permissions(@org,@work,@actor))
              AND NOT s.suspended AND s.home_session_id IS NULL AND encode(sha256(a.password_salt),'hex')=@stamp
              AND s.id=@session AND NOT s.federated AND s.revoked_at IS NULL AND s.issued_at<=@now AND s.expires_at>@now
              AND EXISTS(SELECT FROM identity_events e WHERE e.organization_id=@org AND e.workspace_id=@work
                  AND e.occurred_at=s.issued_at AND e.actor_id=@actor AND e.target_id=@session AND e.action='login.succeeded')
            """, connection, tx);
        Scope(check, actor.Scope);
        check.Parameters.AddWithValue("actor", actor.ActorId);
        check.Parameters.AddWithValue("manage", Permissions.IdentityManage);
        check.Parameters.AddWithValue("session", actor.SessionId);
        check.Parameters.AddWithValue("stamp", grant.CredentialStamp);
        check.Parameters.AddWithValue("now", now);
        return await check.ExecuteScalarAsync(ct) is not null;
    }
}

internal sealed record PlatformProvision(SessionPrincipal Actor, PlatformAdministrator Grant, bool NewOrganization,
    DateTimeOffset? EntitlementExpiresAt)
{
    internal async Task PrepareAsync(NpgsqlConnection connection, NpgsqlTransaction tx, RecordScope target,
        string organizationName, DateTimeOffset now, CancellationToken ct)
    {
        await LockAdministratorAsync(connection, tx, Actor, now, ct);
        if (!await PlatformAuthorization.MatchesAsync(connection, tx, Actor, Grant, now, ct))
            throw new UnauthorizedAccessException();
        if (EntitlementExpiresAt <= now) throw new CommercialProvisioningException();

        // Managed requests may only allocate a fresh scope. Reject an existing scope
        // even when it has no account yet, e.g. an installation awaiting bootstrap.
        await using var reserve = new NpgsqlCommand("""
            INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES(@org,@work)
            """, connection, tx);
        Scope(reserve, target);
        await reserve.ExecuteNonQueryAsync(ct);
        if (NewOrganization)
        {
            await using var create = new NpgsqlCommand("""
                INSERT INTO organization_catalog(id,name,created_at,updated_at,version)
                VALUES(@org,@name,@now,@now,gen_random_uuid())
                """, connection, tx);
            create.Parameters.AddWithValue("org", target.OrganizationId);
            create.Parameters.AddWithValue("name", organizationName);
            create.Parameters.AddWithValue("now", now);
            await create.ExecuteNonQueryAsync(ct);
            await RecordEvent(connection, tx, Actor.Scope, Actor.ActorId, target.OrganizationId, "platform.organization.created", now, ct);
        }
        else
        {
            await using var find = new NpgsqlCommand("SELECT 1 FROM organization_catalog WHERE id=@org FOR SHARE", connection, tx);
            find.Parameters.AddWithValue("org", target.OrganizationId);
            if (await find.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
        }
        await RecordEvent(connection, tx, Actor.Scope, Actor.ActorId, target.WorkspaceId, "platform.workspace.provisioned", now, ct);
    }
}
