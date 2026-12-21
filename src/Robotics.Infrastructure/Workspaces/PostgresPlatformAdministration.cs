using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Application.Workspaces;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;

namespace Robotics.Infrastructure.Workspaces;

public sealed class PostgresPlatformAdministration(NpgsqlDataSource source, RegistryDbContext db, TimeProvider clock,
    PlatformAdministrationSettings settings, PlatformProvisioningPolicy policy, PostgresLocalIdentity identity)
    : IPlatformAdministration
{
    public async Task<bool> CanManageAsync(SessionPrincipal actor, CancellationToken ct)
    {
        if (settings.Grant(actor) is not { } grant) return false;
        await using var connection = await source.OpenConnectionAsync(ct);
        return await PlatformAuthorization.MatchesAsync(connection, null, actor, grant, clock.GetUtcNow(), ct);
    }

    public async Task<PageResult<PlatformWorkspace>> ListAsync(SessionPrincipal actor, DirectoryFilters filters,
        Guid? organizationId, CancellationToken ct)
    {
        var grant = settings.Grant(actor) ?? throw new UnauthorizedAccessException();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)tx.GetDbTransaction();
        if (!await PlatformAuthorization.MatchesAsync(connection, transaction, actor, grant, clock.GetUtcNow(), ct))
            throw new UnauthorizedAccessException();
        if (organizationId == Guid.Empty) throw new ArgumentException("Invalid organization identifier.");
        // Historical catalog imports lack an actor. The empty ID marks unknown audit
        // provenance and can never be selected as a real identity.
        var catalog = db.Database.SqlQueryRaw<PlatformWorkspace>("""
            SELECT w.workspace_id AS "Id", o.id AS "OrganizationId", o.name AS "OrganizationName",
                o.version AS "OrganizationVersion", w.name AS "WorkspaceName", w.version AS "Version",
                coalesce(w.created_by,'00000000-0000-0000-0000-000000000000'::uuid) AS "CreatedBy",
                w.created_at AS "CreatedAt",
                coalesce(w.updated_by,'00000000-0000-0000-0000-000000000000'::uuid) AS "UpdatedBy",
                w.updated_at AS "UpdatedAt"
            FROM workspace_catalog w JOIN organization_catalog o ON w.organization_id=o.id
            """);
        if (organizationId is { } id) catalog = catalog.Where(r => r.OrganizationId == id);
        var filtered = filters.PlatformWorkspaces(catalog);
        var query = filters.Query;
        var unfiltered = await catalog.LongCountAsync(ct);
        var count = await filtered.LongCountAsync(ct);
        var records = await filtered.Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        await PostgresLocalIdentity.RecordEvent(connection, transaction, actor.Scope, actor.ActorId, organizationId,
            "platform.workspaces.listed", clock.GetUtcNow(), ct);
        await tx.CommitAsync(ct);
        return new(records, query.Page, query.PageSize, count, unfiltered);
    }

    public Task<RecordScope> CreateAsync(SessionPrincipal actor, CreateOrganization request, CancellationToken ct) =>
        ProvisionAsync(actor, request.OrganizationId, request.OrganizationName, request.InitialWorkspace(), true, ct);

    public Task<RecordScope> AddAsync(SessionPrincipal actor, Guid organizationId, CreateWorkspace request, CancellationToken ct) =>
        ProvisionAsync(actor, organizationId, null, request, false, ct);

    private async Task<RecordScope> ProvisionAsync(SessionPrincipal actor, Guid? organizationId, string? name,
        CreateWorkspace request, bool createOrganization, CancellationToken ct)
    {
        if (!await CanManageAsync(actor, ct)) throw new UnauthorizedAccessException();
        var organizationName = createOrganization ? IdentityRules.Name(name!) : "";
        var (scope, expires) = await policy.ResolveAsync(createOrganization, organizationId, request.WorkspaceId, ct);
        var platform = new PlatformProvision(actor, settings.Grant(actor)!, createOrganization, expires);
        await identity.ProvisionManagedAsync(scope, organizationName, request, platform, ct);
        return scope;
    }

    public Task<SavedIdentity> RenameAsync(SessionPrincipal actor, Guid organizationId, RenameOrganization request,
        CancellationToken ct)
    {
        var grant = settings.Grant(actor) ?? throw new UnauthorizedAccessException();
        return new IdentityWrite(source, clock).ExecuteAsync(actor, organizationId, async (connection, tx, now, next) =>
        {
            if (!await PlatformAuthorization.MatchesAsync(connection, tx, actor, grant, now, ct))
                throw new UnauthorizedAccessException();
            if (organizationId == Guid.Empty || request.Version == Guid.Empty)
                throw new ArgumentException("Specify an organization and version.");
            await using var rename = new NpgsqlCommand("""
                UPDATE organization_catalog SET name=@name,updated_at=@now,version=@next
                WHERE id=@id AND version=@version
                """, connection, tx);
            IdentityWrite.Bind(rename, actor, organizationId, now, next);
            rename.Parameters.AddWithValue("version", request.Version);
            rename.Parameters.AddWithValue("name", IdentityRules.Name(request.Name));
            if (await rename.ExecuteNonQueryAsync(ct) != 1)
            {
                await using var exists = new NpgsqlCommand("SELECT 1 FROM organization_catalog WHERE id=@id", connection, tx);
                exists.Parameters.AddWithValue("id", organizationId);
                if (await exists.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
                throw new RecordVersionConflictException();
            }
            return "platform.organization.renamed";
        }, ct);
    }
}
