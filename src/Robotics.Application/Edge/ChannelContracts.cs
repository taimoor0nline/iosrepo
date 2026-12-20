using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Edge;

public sealed record CreateChannel(Guid AssetId, Guid GatewayId, string Code, string Name, string Protocol,
    string SourceRef, string Unit, string SourceKind, int MinIntervalSeconds);
public sealed record ReuseChannelTemplate(Guid Version,Guid SourceProfileId,Guid TargetProfileId,Guid GatewayId,string Code,string Name,string SourceRef,string CompatibilityReference);
public sealed record ApproveChannel(Guid Version, string ApprovalReference);
public sealed record ChannelEntry(Guid Id, Guid AssetId, Guid GatewayId, Guid SiteId, string Code, string Name,
    string Protocol, string SourceRef, string Unit, string SourceKind, int MinIntervalSeconds,
    string Lifecycle, string? ApprovalReference, Guid? ApprovedRevision,
    Guid CreatedBy, DateTimeOffset CreatedAt, Guid UpdatedBy, DateTimeOffset UpdatedAt, Guid Version,
    Guid? TemplateChannelId,Guid? TemplateChannelRevision,Guid? TemplateSourceProfileId,Guid? TemplateSourceProfileRevision,Guid? TemplateTargetProfileId,Guid? TemplateTargetProfileRevision,string? TemplateCompatibilityReference) : IDirectoryEntry;
public sealed record DeviceChannel(Guid Id, Guid AssetId, string Code, string Protocol, string SourceRef,
    string Unit, string SourceKind, int MinIntervalSeconds, Guid ApprovedRevision);
public interface IChannelRegistry
{
    Task<PageResult<ChannelEntry>> ListAsync(RecordScope scope, DirectoryFilters filters, CancellationToken ct);
    Task<ChannelEntry?> FindAsync(RecordScope scope, Guid id, CancellationToken ct);
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor, CreateChannel request, CancellationToken ct);
    Task<SavedIdentity> ReuseAsync(SessionPrincipal actor,Guid sourceId,ReuseChannelTemplate request,CancellationToken ct);
    Task<SavedIdentity> ApproveAsync(SessionPrincipal actor, Guid id, ApproveChannel request, CancellationToken ct);
    Task<SavedIdentity> RetireAsync(SessionPrincipal actor, Guid id, EdgeVersion request, CancellationToken ct);
    Task<IReadOnlyList<DeviceChannel>?> DeviceChannelsAsync(string? token, CancellationToken ct);
}
