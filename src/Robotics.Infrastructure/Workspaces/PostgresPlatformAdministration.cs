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

    public async Task<OrganizationCatalogExport> ExportAsync(SessionPrincipal actor, Guid organizationId, CancellationToken ct)
    {
        var grant=settings.Grant(actor) ?? throw new UnauthorizedAccessException();
        if(organizationId==Guid.Empty) throw new ArgumentException("Specify an organization.");
        await using var connection=await source.OpenConnectionAsync(ct);
        await using var tx=await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var now=clock.GetUtcNow();
        if(!await PlatformAuthorization.MatchesAsync(connection,tx,actor,grant,now,ct))
            throw new UnauthorizedAccessException();
        string name; Guid version;
        await using(var organization=new NpgsqlCommand("SELECT name,version FROM organization_catalog WHERE id=@id",connection,tx))
        {
            organization.Parameters.AddWithValue("id",organizationId);
            await using var row=await organization.ExecuteReaderAsync(ct);
            if(!await row.ReadAsync(ct))throw new KeyNotFoundException();
            name=row.GetString(0);version=row.GetGuid(1);
        }
        var workspaces=new List<CatalogWorkspace>();
        await using(var command=new NpgsqlCommand("""
            SELECT w.workspace_id,w.name,w.version,w.created_at,w.updated_at,
                (SELECT count(*) FROM identity_accounts a WHERE (a.organization_id,a.workspace_id)=(w.organization_id,w.workspace_id)
                    AND a.enabled AND a.deleted_at IS NULL),
                (SELECT count(*) FROM edge_credentials e WHERE (e.organization_id,e.workspace_id)=(w.organization_id,w.workspace_id) AND e.state='active')
            FROM (SELECT * FROM workspace_catalog WHERE organization_id=@id ORDER BY workspace_id LIMIT 501) w
            ORDER BY w.workspace_id
            """,connection,tx))
        {
            command.Parameters.AddWithValue("id",organizationId);command.CommandTimeout=10;
            await using var rows=await command.ExecuteReaderAsync(ct);
            while(await rows.ReadAsync(ct))
            {
                if(workspaces.Count==500)throw new CatalogExportLimitException();
                workspaces.Add(new(rows.GetGuid(0),organizationId,rows.GetString(1),rows.GetGuid(2),
                    rows.GetFieldValue<DateTimeOffset>(3),rows.GetFieldValue<DateTimeOffset>(4),rows.GetInt64(5),rows.GetInt64(6)));
            }
        }
        await PostgresLocalIdentity.RecordEvent(connection,tx,actor.Scope,actor.ActorId,organizationId,
            "platform.organization.catalog-exported",now,ct);
        await tx.CommitAsync(ct);
        return new(1,organizationId,name,version,now,workspaces);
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
