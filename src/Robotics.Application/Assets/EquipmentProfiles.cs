using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Assets;

public sealed record CreateEquipmentProfile(Guid AssetId,int Revision,string Name,string Manufacturer,string Model,string DocumentReference);
public sealed record EditEquipmentProfile(Guid Version,string Name,string Manufacturer,string Model,string DocumentReference);
public sealed record ApproveEquipmentProfile(Guid Version,string ApprovalReference);
public sealed record ReuseEquipmentProfile(Guid Version,Guid AssetId,int Revision,string CompatibilityReference);
public sealed record ChangeEquipmentProfile(Guid Version);
public sealed record EquipmentProfileEntry(Guid Id,Guid AssetId,string AssetCode,int Revision,string Name,string? Manufacturer,string? Model,
    string? DocumentReference,string Lifecycle,string? ApprovalReference,Guid? ApprovedRevision,Guid? ApprovedBy,DateTimeOffset? ApprovedAt,
    Guid? CopiedFromId,string? CompatibilityReference,Guid CreatedBy,DateTimeOffset CreatedAt,Guid UpdatedBy,DateTimeOffset UpdatedAt,Guid Version) : IDirectoryEntry;
public interface IEquipmentProfiles
{
    Task<PageResult<EquipmentProfileEntry>> ListAsync(RecordScope scope,DirectoryFilters filters,CancellationToken ct);
    Task<EquipmentProfileEntry?> FindAsync(RecordScope scope,Guid id,CancellationToken ct);
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateEquipmentProfile request,CancellationToken ct);
    Task<SavedIdentity> ReuseAsync(SessionPrincipal actor,Guid sourceId,ReuseEquipmentProfile request,CancellationToken ct);
    Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditEquipmentProfile request,CancellationToken ct);
    Task<SavedIdentity> ApproveAsync(SessionPrincipal actor,Guid id,ApproveEquipmentProfile request,CancellationToken ct);
    Task<SavedIdentity> RetireAsync(SessionPrincipal actor,Guid id,ChangeEquipmentProfile request,CancellationToken ct);
}
