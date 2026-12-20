using Robotics.Application.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
namespace Robotics.Application.Integrations;
public sealed record ExternalReferenceData(string SystemType,string SystemName,string ExternalId,string Reference);
public sealed record CreateExternalReference(Guid AssetId,ExternalReferenceData Data);
public sealed record EditExternalReference(Guid Version,ExternalReferenceData Data);
public sealed record ExternalReferenceVersion(Guid Version);
public sealed record ExternalReferenceEntry(Guid Id,Guid AssetId,string AssetCode,string SystemType,string SystemName,string ExternalId,string Reference,string Lifecycle,
    Guid CreatedBy,DateTimeOffset CreatedAt,Guid UpdatedBy,DateTimeOffset UpdatedAt,Guid Version):IDirectoryEntry;
public sealed record HandoffAsset(Guid Id,string Code,string Name,Guid SiteId,string Status);
public sealed record HandoffProfile(Guid Id,int Revision,Guid ApprovedRevision,string Name,string Manufacturer,string Model,string DocumentReference);
public sealed record HandoffChannel(Guid Id,Guid ApprovedRevision,string Code,string Name,string Protocol,string Unit,string SourceKind);
public sealed record HandoffReference(string SystemType,string SystemName,string ExternalId,string Reference);
public sealed record AssetHandoff(int SchemaVersion,string PackageKind,Guid OrganizationId,Guid WorkspaceId,DateTimeOffset GeneratedAt,HandoffAsset Asset,
    HandoffProfile[] Profiles,HandoffChannel[] Channels,HandoffReference[] ExternalReferences);
public sealed record SimulationCapture(int SchemaVersion,string PackageKind,DateTimeOffset GeneratedAt,AssetHandoff AssetHandoff,ObservationRecording Telemetry);
public static class ExternalReferenceRules
{
    public static ExternalReferenceData Validate(ExternalReferenceData r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if(r.SystemType is not ("eam" or "cmms" or "erp" or "scada" or "simvora" or "perception"))throw new ArgumentException("Invalid external system type.");
        return r with {SystemName=IdentityRules.Name(r.SystemName,120),ExternalId=IdentityRules.Name(r.ExternalId),Reference=IdentityRules.Name(r.Reference)};
    }
}
public interface IAssetHandoff
{
    Task<PageResult<ExternalReferenceEntry>> ListAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct);
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateExternalReference r,CancellationToken ct);
    Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditExternalReference r,CancellationToken ct);
    Task<SavedIdentity> RetireAsync(SessionPrincipal actor,Guid id,ExternalReferenceVersion r,CancellationToken ct);
    Task<AssetHandoff?> ExportAsync(RecordScope scope,Guid assetId,CancellationToken ct);
}
