using System.Data;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using Robotics.Application.Lists;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Persistence;

public sealed class AssetListReader(RegistryDbContext context) : IAssetListReader
{
    public async Task<PageResult<AssetRecord>> ReadAsync(RecordScope authorizedScope, ListQuery query,
        AssetSortField sortBy = AssetSortField.Code, AssetStatus? status = null,
        CancellationToken cancellationToken = default)
        => await ReadCoreAsync(context.Assets.AsNoTracking(),authorizedScope,query,sortBy,status,cancellationToken);

    public Task<PageResult<AssetRecord>> ReadForPartnerAsync(RecordScope scope,Guid actorId,ListQuery query,AssetSortField sortBy,AssetStatus? status,CancellationToken ct) =>
        ReadCoreAsync(PartnerAssets(scope,actorId),scope,query,sortBy,status,ct);

    public Task<AssetRecord?> FindForPartnerAsync(RecordScope scope,Guid actorId,Guid assetId,CancellationToken ct) =>
        PartnerAssets(scope,actorId).SingleOrDefaultAsync(a=>a.OrganizationId==scope.OrganizationId && a.WorkspaceId==scope.WorkspaceId && a.Id==assetId,ct);

    private IQueryable<AssetRecord> PartnerAssets(RecordScope scope,Guid actorId)
    {
        var allowed=context.Database.SqlQueryRaw<Guid>("""
            SELECT a.id AS "Value" FROM partner_sites g JOIN partner_accounts pa
            ON (pa.organization_id,pa.workspace_id,pa.id)=(g.organization_id,g.workspace_id,g.partner_account_id)
            JOIN assets a ON (a.organization_id,a.workspace_id,a.site_id)=(g.organization_id,g.workspace_id,g.site_id)
            WHERE pa.organization_id=@partner_org AND pa.workspace_id=@partner_work AND pa.account_id=@partner_actor
              AND (g.asset_ids IS NULL OR a.id=ANY(g.asset_ids))
            """,new NpgsqlParameter("partner_org",scope.OrganizationId),new NpgsqlParameter("partner_work",scope.WorkspaceId),new NpgsqlParameter("partner_actor",actorId));
        return context.Assets.AsNoTracking().Where(a=>allowed.Contains(a.Id));
    }

    private async Task<PageResult<AssetRecord>> ReadCoreAsync(IQueryable<AssetRecord> source,RecordScope authorizedScope,ListQuery query,
        AssetSortField sortBy,AssetStatus? status,CancellationToken cancellationToken)
    {
        var prepared = AssetLists.Prepare(source, authorizedScope, query, sortBy, status);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var unfiltered = await prepared.Scoped.LongCountAsync(cancellationToken);
        var filtered = await prepared.Filtered.LongCountAsync(cancellationToken);
        var items = await prepared.Items.ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new PageResult<AssetRecord>(items, prepared.Page, prepared.PageSize, filtered, unfiltered);
    }
}
