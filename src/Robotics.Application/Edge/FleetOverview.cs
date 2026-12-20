using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
namespace Robotics.Application.Edge;
public sealed record FleetEntry(Guid Id,string Code,string Name,string SiteName,string AssetStatus,long ApprovedChannels,long MeasuredChannels,long LinkedGateways,long OnlineGateways,
    DateTimeOffset? LastGoodMeasuredAt,DateTimeOffset? LastGoodFixtureAt,string DataStatus,long UnacknowledgedAdvisories,long RetrofitProjects,
    Guid CreatedBy,DateTimeOffset CreatedAt,Guid UpdatedBy,DateTimeOffset UpdatedAt,Guid Version):IDirectoryEntry;
public interface IFleetOverview
{
    Task<PageResult<FleetEntry>> ListAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct);
}
