using Robotics.Application.Identity;
using Robotics.Domain.Assets;

namespace Robotics.Application.Assets;

public sealed record CreateAsset(Guid SiteId,string Code,string Name,string Status);
public sealed record EditAsset(string Name,string Status,Guid Version);
public sealed record ArchiveAsset(Guid Version);
public sealed record AssignAssetLocation(Guid Version,Guid? LocationId);

public interface IAssetManagement
{
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateAsset request,CancellationToken ct);
    Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditAsset request,CancellationToken ct);
    Task<SavedIdentity> AssignLocationAsync(SessionPrincipal actor,Guid id,AssignAssetLocation request,CancellationToken ct);
    Task<SavedIdentity> ArchiveAsync(SessionPrincipal actor,Guid id,ArchiveAsset request,CancellationToken ct);
}

public static class AssetManagementRules
{
    public static AssetStatus ParseStatus(string? value)=>value switch
    {
        "planned"=>AssetStatus.Planned,"active"=>AssetStatus.Active,"inactive"=>AssetStatus.Inactive,
        _=>throw new ArgumentException("Invalid registration status.",nameof(value))
    };
}
