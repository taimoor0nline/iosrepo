using Npgsql;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresServiceAccounts(NpgsqlDataSource dataSource, TimeProvider clock) : IServiceAccounts
{
    public async Task<ServiceCredential> CreateAsync(SessionPrincipal admin, CreateServiceAccount request, CancellationToken ct)
    {
        var username = CredentialProtection.NormalizeUsername(request.Username);
        var account = new ActorRecord(Guid.NewGuid(), admin.Scope, ActorKind.Service, request.DisplayName);
        if (request.RoleId == Guid.Empty) throw new ArgumentException("Role required.", "roleId");
        var version = Guid.NewGuid();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await LockAdministratorAsync(connection, transaction, admin, clock.GetUtcNow(), ct);
        await CheckRoleAsync(connection, transaction, admin.Scope, request.RoleId, ct);
        var now = clock.GetUtcNow();
        await using var create = new NpgsqlCommand("""
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name)
                VALUES (@org,@work,@id,1,@display);
            INSERT INTO identity_accounts(organization_id,workspace_id,id,username,role_id,enabled,
                created_by,created_at,updated_by,updated_at,version)
                VALUES (@org,@work,@id,@username,@role,true,@admin,@now,@admin,@now,@version);
            """, connection, transaction);
        Scope(create, admin.Scope);
        create.Parameters.AddWithValue("id", account.Id);
        create.Parameters.AddWithValue("display", account.DisplayName);
        create.Parameters.AddWithValue("username", username);
        create.Parameters.AddWithValue("role", request.RoleId);
        create.Parameters.AddWithValue("admin", admin.ActorId);
        create.Parameters.AddWithValue("now", now);
        create.Parameters.AddWithValue("version", version);
        await create.ExecuteNonQueryAsync(ct);
        var credential = await IssueAsync(connection, transaction, admin.Scope, account.Id, version, now, ct);
        await RecordEvent(connection, transaction, admin.Scope, admin.ActorId, account.Id, "service.created", now, ct);
        await transaction.CommitAsync(ct);
        return credential;
    }

    public async Task<ServiceCredential> RotateAsync(SessionPrincipal admin, Guid id, Guid version, CancellationToken ct) =>
        (await ChangeAsync(admin, id, version, rotate: true, ct))!;

    public async Task DisableAsync(SessionPrincipal admin, Guid id, Guid version, CancellationToken ct) =>
        await ChangeAsync(admin, id, version, rotate: false, ct);

    private async Task<ServiceCredential?> ChangeAsync(SessionPrincipal admin, Guid id, Guid version, bool rotate,
        CancellationToken ct)
    {
        if (version == Guid.Empty) throw new ArgumentException("Version required.", nameof(version));
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await LockAdministratorAsync(connection, transaction, admin, clock.GetUtcNow(), ct);

        Guid roleId;
        await using (var target = new NpgsqlCommand("""
            SELECT a.version,a.role_id FROM identity_accounts a
            JOIN actors p USING (organization_id,workspace_id,id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@id AND p.kind=1
                AND a.enabled AND a.deleted_at IS NULL
            FOR UPDATE OF a
            """, connection, transaction))
        {
            Scope(target, admin.Scope);
            target.Parameters.AddWithValue("id", id);
            await using var reader = await target.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException();
            if (reader.GetGuid(0) != version) throw new RecordVersionConflictException();
            roleId = reader.GetGuid(1);
        }
        if (rotate) await CheckRoleAsync(connection, transaction, admin.Scope, roleId, ct);

        var now = clock.GetUtcNow();
        var next = Guid.NewGuid();
        await using var change = new NpgsqlCommand("""
            UPDATE identity_accounts SET enabled=@enabled,updated_by=@admin,updated_at=@now,version=@next
            WHERE organization_id=@org AND workspace_id=@work AND id=@id;
            UPDATE identity_sessions SET revoked_at=@now
            WHERE organization_id=@org AND workspace_id=@work AND account_id=@id AND revoked_at IS NULL;
            """, connection, transaction);
        Scope(change, admin.Scope);
        change.Parameters.AddWithValue("id", id);
        change.Parameters.AddWithValue("enabled", rotate);
        change.Parameters.AddWithValue("admin", admin.ActorId);
        change.Parameters.AddWithValue("now", now);
        change.Parameters.AddWithValue("next", next);
        await change.ExecuteNonQueryAsync(ct);

        var credential = rotate ? await IssueAsync(connection, transaction, admin.Scope, id, next, now, ct) : null;
        await RecordEvent(connection, transaction, admin.Scope, admin.ActorId, id,
            rotate ? "service.rotated" : "service.disabled", now, ct);
        await transaction.CommitAsync(ct);
        return credential;
    }

    private static async Task CheckRoleAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        RecordScope scope, Guid roleId, CancellationToken ct)
    {
        await using var role = new NpgsqlCommand("""
            SELECT permissions FROM identity_roles
            WHERE organization_id=@org AND workspace_id=@work AND id=@role FOR SHARE
            """, connection, transaction);
        Scope(role, scope);
        role.Parameters.AddWithValue("role", roleId);
        if (await role.ExecuteScalarAsync(ct) is not string[] permissions) throw new KeyNotFoundException();
        ServiceAccountPolicy.ValidateRole(permissions);
    }

    private static async Task<ServiceCredential> IssueAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        RecordScope scope, Guid id, Guid version, DateTimeOffset now, CancellationToken ct)
    {
        var (token, hash) = CredentialProtection.NewToken();
        var expires = now.Add(ServiceAccountPolicy.CredentialLifetime);
        await using var issue = new NpgsqlCommand("""
            INSERT INTO identity_sessions(id,organization_id,workspace_id,account_id,token_hash,issued_at,expires_at)
                VALUES (@session,@org,@work,@id,@hash,@now,@expires)
            """, connection, transaction);
        Scope(issue, scope);
        issue.Parameters.AddWithValue("session", Guid.NewGuid());
        issue.Parameters.AddWithValue("id", id);
        issue.Parameters.AddWithValue("hash", hash);
        issue.Parameters.AddWithValue("now", now);
        issue.Parameters.AddWithValue("expires", expires);
        await issue.ExecuteNonQueryAsync(ct);
        return new ServiceCredential(id, version, token, expires);
    }
}
