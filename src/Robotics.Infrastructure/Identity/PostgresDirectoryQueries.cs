using Npgsql;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;
using Robotics.Infrastructure.Persistence;

namespace Robotics.Infrastructure.Identity;

public sealed class PostgresDirectoryQueries(RegistryDbContext db) : IDirectoryQueries
{
    public Task<PageResult<ActorDirectoryEntry>> ActorsAsync(RecordScope scope, ListQuery query, CancellationToken ct)
    {
        var all = Actors(scope);
        var filtered = query.Search?.ToLowerInvariant() is { } search
            ? all.Where(x => x.DisplayName.ToLower().Contains(search)) : all;
        return PageAsync(all, filtered.OrderBy(x => x.DisplayName).ThenBy(x => x.Id), query, ct);
    }

    private IQueryable<ActorDirectoryEntry> Actors(RecordScope scope) => db.Database.SqlQueryRaw<ActorDirectoryEntry>("""
        SELECT id AS "Id",display_name AS "DisplayName" FROM actors
        WHERE organization_id=@actor_org AND workspace_id=@actor_work
        """,new NpgsqlParameter("actor_org",scope.OrganizationId),new NpgsqlParameter("actor_work",scope.WorkspaceId));

    public async Task<IReadOnlyList<ActorDirectoryEntry>> ActorNamesAsync(RecordScope scope, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count is < 1 or > 200) throw new ArgumentException("Specify 1–200 actor IDs.");
        return await Actors(scope).Where(x => ids.Contains(x.Id)).ToListAsync(ct);
    }

    public Task<PageResult<UserDirectoryEntry>> AccountsAsync(RecordScope scope, ActorKind kind,
        DirectoryFilters filters, CancellationToken ct)
    {
        var scoped = Accounts(scope, kind);
        return PageAsync(scoped, filters.Accounts(scoped), filters.Query, ct);
    }

    public Task<UserDirectoryEntry?> AccountAsync(RecordScope scope, ActorKind kind, Guid id, CancellationToken ct) =>
        Accounts(scope, kind).SingleOrDefaultAsync(x => x.Id == id, ct);

    public Task<PageResult<RoleDirectoryEntry>> RolesAsync(RecordScope scope, DirectoryFilters filters, CancellationToken ct)
    {
        var scoped = Roles(scope);
        return PageAsync(scoped, filters.Roles(scoped), filters.Query, ct);
    }

    public Task<RoleDirectoryEntry?> RoleAsync(RecordScope scope, Guid id, CancellationToken ct) =>
        Roles(scope).SingleOrDefaultAsync(x => x.Id == id, ct);

    // Explicit parameter names keep scope IDs distinct from EF-generated paging parameters.
    private IQueryable<UserDirectoryEntry> Accounts(RecordScope scope, ActorKind kind) =>
        db.Database.SqlQueryRaw<UserDirectoryEntry>("""
            SELECT a.id AS "Id", a.username AS "Username", p.display_name AS "DisplayName",
                   a.enabled AS "Enabled", a.role_id AS "RoleId", r.name AS "RoleName",
                   a.created_by AS "CreatedBy", a.created_at AS "CreatedAt", a.updated_by AS "UpdatedBy",
                   a.updated_at AS "UpdatedAt", a.version AS "Version",
                   COALESCE(extra.ids, ARRAY[]::uuid[]) AS "AdditionalRoleIds",
                   COALESCE(extra.names, ARRAY[]::text[]) AS "AdditionalRoleNames"
            FROM identity_accounts a
            JOIN actors p ON (p.organization_id, p.workspace_id, p.id) = (a.organization_id, a.workspace_id, a.id)
            JOIN identity_roles r ON (r.organization_id, r.workspace_id, r.id) = (a.organization_id, a.workspace_id, a.role_id)
            LEFT JOIN LATERAL (
                SELECT array_agg(er.id ORDER BY er.name) ids, array_agg(er.name::text ORDER BY er.name) names
                FROM identity_account_roles ar JOIN identity_roles er
                  ON (er.organization_id,er.workspace_id,er.id)=(ar.organization_id,ar.workspace_id,ar.role_id)
                WHERE (ar.organization_id,ar.workspace_id,ar.account_id)=(a.organization_id,a.workspace_id,a.id)
            ) extra ON true
            WHERE a.organization_id = @directory_org AND a.workspace_id = @directory_work
              AND p.kind = @directory_kind AND a.deleted_at IS NULL
            """, new NpgsqlParameter("directory_org", scope.OrganizationId),
            new NpgsqlParameter("directory_work", scope.WorkspaceId), new NpgsqlParameter("directory_kind", (int)kind));

    private IQueryable<RoleDirectoryEntry> Roles(RecordScope scope) =>
        db.Database.SqlQueryRaw<RoleDirectoryEntry>("""
            SELECT id AS "Id", name AS "Name", permissions AS "Permissions", created_by AS "CreatedBy",
                   created_at AS "CreatedAt", updated_by AS "UpdatedBy", updated_at AS "UpdatedAt", version AS "Version"
            FROM identity_roles WHERE organization_id = @directory_org AND workspace_id = @directory_work
            """, new NpgsqlParameter("directory_org", scope.OrganizationId),
            new NpgsqlParameter("directory_work", scope.WorkspaceId));

    private async Task<PageResult<T>> PageAsync<T>(IQueryable<T> scoped, IOrderedQueryable<T> filtered,
        ListQuery query, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var unfilteredCount = await scoped.LongCountAsync(ct);
        var totalCount = await filtered.LongCountAsync(ct);
        var items = await filtered.Skip(query.Offset).Take(query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new PageResult<T>(items, query.Page, query.PageSize, totalCount, unfilteredCount);
    }
}
