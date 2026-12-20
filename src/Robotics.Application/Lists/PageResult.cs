using Robotics.Domain.Assets;
using Robotics.Domain.Records;

namespace Robotics.Application.Lists;

public sealed record PageResult<T>(
    IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount, long UnfilteredCount);

public interface IAssetListReader
{
    Task<PageResult<AssetRecord>> ReadAsync(RecordScope authorizedScope, ListQuery query,
        AssetSortField sortBy = AssetSortField.Code, AssetStatus? status = null,
        CancellationToken cancellationToken = default);
    Task<PageResult<AssetRecord>> ReadForPartnerAsync(RecordScope scope, Guid actorId,ListQuery query,AssetSortField sortBy,
        AssetStatus? status,CancellationToken ct);
    Task<AssetRecord?> FindForPartnerAsync(RecordScope scope,Guid actorId,Guid assetId,CancellationToken ct);
}
