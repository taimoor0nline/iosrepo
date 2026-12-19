using System.Data;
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
    {
        var prepared = AssetLists.Prepare(context.Assets.AsNoTracking(), authorizedScope, query, sortBy, status);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var unfiltered = await prepared.Scoped.LongCountAsync(cancellationToken);
        var filtered = await prepared.Filtered.LongCountAsync(cancellationToken);
        var items = await prepared.Items.ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new PageResult<AssetRecord>(items, prepared.Page, prepared.PageSize, filtered, unfiltered);
    }
}
