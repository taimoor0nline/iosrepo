using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Application.Workspaces;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Persistence;

namespace Robotics.Infrastructure.Workspaces;

internal static class WorkspaceQueries
{
    private const string Empty = "NULL::uuid";
    private const string EmptyText = "NULL::text";
    private static string Join(string table, string alias, string foreign) =>
        $"JOIN {table} {alias} ON ({alias}.organization_id,{alias}.workspace_id,{alias}.id)=(r.organization_id,r.workspace_id,r.{foreign})";
    private static string LeftJoin(string table, string alias, string foreign) => "LEFT " + Join(table,alias,foreign);
    private static string AccountJoin =>
        "JOIN identity_accounts a ON (a.organization_id,a.workspace_id,a.id)=(r.organization_id,r.workspace_id,r.account_id) " +
        "JOIN actors p ON (p.organization_id,p.workspace_id,p.id)=(a.organization_id,a.workspace_id,a.id)";

    internal sealed record Shape(string Table, string Joins = "", string Code = "r.code", string Name = "r.name",
        string Parent = Empty, string ParentName = EmptyText, string Account = Empty, string Site = Empty,
        string AssetIds = "NULL::uuid[]");

    internal static Shape For(WorkspaceResource resource) => resource switch
    {
        WorkspaceResource.Teams => new("teams"),
        WorkspaceResource.Customers => new("customers"),
        WorkspaceResource.Partners => new("service_partners"),
        WorkspaceResource.Sites => new("sites", LeftJoin("customers","c","customer_id"), Parent:"r.customer_id", ParentName:"c.name"),
        WorkspaceResource.Locations => new("asset_locations", Join("sites","s","site_id"), Parent:"r.site_id", ParentName:"s.name"),
        WorkspaceResource.TeamMembers => new("team_members", Join("teams","t","team_id")+" "+AccountJoin,
            "a.username","p.display_name","r.team_id","t.name","r.account_id"),
        WorkspaceResource.PartnerAccounts => new("partner_accounts", LeftJoin("service_partners","t","partner_id")+" "+AccountJoin,
            "a.username","p.display_name","r.partner_id","COALESCE(t.name,'Internal staff')","r.account_id"),
        WorkspaceResource.PartnerSites => new("partner_sites", Join("sites","s","site_id")+" "+Join("partner_accounts","pa","partner_account_id")+
            " JOIN actors p ON (p.organization_id,p.workspace_id,p.id)=(pa.organization_id,pa.workspace_id,pa.account_id)"+
            " JOIN identity_accounts a ON (a.organization_id,a.workspace_id,a.id)=(p.organization_id,p.workspace_id,p.id)",
            "s.code","s.name","r.partner_account_id","p.display_name || ' (' || a.username || ')'","pa.account_id","r.site_id","r.asset_ids"),
        WorkspaceResource.CoreBindings => new("core_bindings",AccountJoin,"r.tenant_public_id","r.key_public_id",
            Empty,"p.display_name","r.account_id"),
        _ => throw new ArgumentException("Unknown workspace directory.")
    };

    private static IQueryable<WorkspaceEntry> Rows(RegistryDbContext db, RecordScope scope, WorkspaceResource resource)
    {
        var shape = resource == WorkspaceResource.SiteAssets
            ? new Shape("assets", Parent:"r.site_id", Site:"r.site_id")
            : For(resource);
        // Every interpolated identifier/SQL expression is selected from the fixed enum descriptors above.
#pragma warning disable EF1002
        return db.Database.SqlQueryRaw<WorkspaceEntry>($"""
            SELECT r.id AS "Id",{shape.Code} AS "Code",{shape.Name} AS "Name",
                {shape.Parent} AS "ParentId",{shape.ParentName} AS "ParentName",{shape.Account} AS "AccountId",{shape.Site} AS "SiteId",
                r.created_by AS "CreatedBy",r.created_at AS "CreatedAt",r.updated_by AS "UpdatedBy",
                r.updated_at AS "UpdatedAt",r.version AS "Version",{shape.AssetIds} AS "AssetIds"
            FROM {shape.Table} r {shape.Joins}
            WHERE r.organization_id=@catalog_org AND r.workspace_id=@catalog_work
            """,new NpgsqlParameter("catalog_org",scope.OrganizationId),new NpgsqlParameter("catalog_work",scope.WorkspaceId));
#pragma warning restore EF1002
    }

    public static Task<WorkspaceEntry?> FindAsync(RegistryDbContext db, RecordScope scope, WorkspaceResource resource, Guid id, CancellationToken ct) =>
        Rows(db, scope, resource).SingleOrDefaultAsync(x=>x.Id==id,ct);

    public static async Task<PageResult<WorkspaceEntry>> ListAsync(RegistryDbContext db, RecordScope scope, WorkspaceResource resource,
        DirectoryFilters filters, CancellationToken ct,Guid? locationSite=null)
    {
        if(resource==WorkspaceResource.SiteAssets && (locationSite is null || locationSite==Guid.Empty))
            throw new ArgumentException("Select a site first.");
        if(locationSite is not null && resource is not (WorkspaceResource.Locations or WorkspaceResource.SiteAssets))
            throw new ArgumentException("This directory does not support site filtering.");
        var scoped=Rows(db,scope,resource);
        if(locationSite is Guid site)scoped=scoped.Where(r=>r.ParentId==site);
        var filtered=filters.WorkspaceEntries(scoped);
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var all=await scoped.LongCountAsync(ct);
        var count=await filtered.LongCountAsync(ct);
        var records=await filtered.Skip(filters.Query.Offset).Take(filters.Query.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(records,filters.Query.Page,filters.Query.PageSize,count,all);
    }
}
