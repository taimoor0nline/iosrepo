using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Assets;

public sealed record EngineeringInput(string Code,string Name,string Reference,string Detail,string? Category,decimal? Quantity,string? Unit,string? Outcome,string? Digest,DateTimeOffset? OccurredAt,string? EvidenceSource=null);
public sealed record CreateEngineeringRecord(Guid? ProfileId,Guid? ProjectId,EngineeringInput Data);
public sealed record EditEngineeringRecord(Guid Version,EngineeringInput Data);
public sealed record ReviewEngineeringRecord(Guid Version,string ReviewReference);
public sealed record EngineeringEntry(Guid Id,string Kind,Guid? ProjectId,string? ProjectCode,Guid ProfileId,Guid ProfileRevision,string Code,string Name,
    string Reference,string Detail,string? Category,decimal? Quantity,string? Unit,string? Outcome,string? Digest,DateTimeOffset? OccurredAt,
    string? EvidenceSource,bool ImportedResult,Guid? CopiedFromId,string? CopyReference,string Lifecycle,string? ReviewReference,Guid? ReviewedBy,DateTimeOffset? ReviewedAt,
    Guid CreatedBy,DateTimeOffset CreatedAt,Guid UpdatedBy,DateTimeOffset UpdatedAt,Guid Version,
    Guid? TestCaseId,Guid? TestCaseVersion,string? TestCaseCode,string? RollbackReference):IDirectoryEntry;

public static class EngineeringRules
{
    public static string Kind(string kind)=>kind is "project" or "component" or "bom" or "checklist" or "robot-model" or "firmware" or "validation" or "handover" or "test-case"
        ?kind:throw new ArgumentException("Unknown engineering record kind.");
    private static string Detail(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);var result=value.Trim();
        if(result.Length>500||result.Any(ch=>char.IsControl(ch)&&ch!='\n'&&ch!='\r'&&ch!='\t'))throw new ArgumentException("Invalid details.");
        return result;
    }
    public static EngineeringInput Validate(string kind,EngineeringInput r,DateTimeOffset now)
    {
        Kind(kind);ArgumentNullException.ThrowIfNull(r);
        var code=IdentityRules.Name(r.Code,64);
        if(!code.All(ch=>char.IsAsciiLetterOrDigit(ch)||ch is '-' or '_' or '.'))throw new ArgumentException("Code must contain letters, numbers, dot, hyphen or underscore.");
        var category=r.Category;var outcome=r.Outcome;
        var validCategory=kind switch {
            "project"=>category is null||PilotEvidenceRequirements.Industries.Contains(category,StringComparer.Ordinal),
            "component"=>category is "plc" or "ecu" or "gateway" or "sensor" or "actuator" or "controller" or "other",
            "checklist"=>category is not null&&PilotEvidenceRequirements.Categories.Contains(category,StringComparer.Ordinal),
            "robot-model"=>category is "arm" or "mobile" or "quadruped" or "biped" or "other",
            "firmware"=>category is "esp32" or "stm32" or "arduino" or "raspberry-pi" or "jetson" or "rp2040" or "rp2350" or "other",
            "validation" or "test-case"=>category is "sil" or "hil" or "bench" or "site" or "inspection",
            _=>category is null
        };
        if(!validCategory)throw new ArgumentException("Invalid record category.");
        if(kind is "checklist" or "validation") {
            if(outcome is not ("pass" or "fail" or "blocked"))throw new ArgumentException("Recorded outcome is required.");
            if(r.OccurredAt is null||r.OccurredAt>now.AddMinutes(5))throw new ArgumentException("A valid evidence date is required.");
        } else if(outcome is not null||r.OccurredAt is not null)throw new ArgumentException("Outcome and evidence date are not supported for this record.");
        if(kind=="validation"){
            var validSource=r.EvidenceSource=="not-executed"&&outcome=="blocked"||
                category=="sil"&&(r.EvidenceSource is "fixture" or "external-simulation")||
                category=="inspection"&&r.EvidenceSource=="external-perception"||
                (category is "hil" or "bench" or "site") && r.EvidenceSource=="measured";
            if(!validSource)throw new ArgumentException("Declare evidence provenance; simulated evidence cannot be recorded as a physical pass.");
        }else if(r.EvidenceSource is not null)throw new ArgumentException("Evidence source is only valid for validation records.");
        if(kind=="bom"){
            if(r.Quantity is null or <=0 or >1000000000||decimal.Round(r.Quantity.Value,4)!=r.Quantity.Value)throw new ArgumentException("Positive BOM quantity with at most four decimals required.");
            IdentityRules.Name(r.Unit!,32);
        } else if(r.Quantity is not null||r.Unit is not null)throw new ArgumentException("Quantity and unit are only valid for BOM records.");
        if(kind is "robot-model" or "firmware" or "validation"){
            if(r.Digest is null||r.Digest.Length!=64||!r.Digest.All(char.IsAsciiHexDigit))throw new ArgumentException("Evidence/artifact SHA-256 is required.");
        } else if(r.Digest is not null)throw new ArgumentException("Digest is not supported for this record.");
        return r with {Code=code,Name=IdentityRules.Name(r.Name),Reference=IdentityRules.Name(r.Reference),Detail=Detail(r.Detail),
            Unit=r.Unit?.Trim(),Digest=r.Digest?.ToLowerInvariant()};
    }
}
public sealed record LinkValidationCase(Guid Version,Guid TestCaseId,Guid TestCaseVersion,string RollbackReference);
public sealed record ReuseReviewedBom(Guid Version,Guid SourceProjectId,string CodePrefix,string CompatibilityReference);
public sealed record ReusedBomReceipt(Guid Id,Guid Version,int CopiedRecords);
public interface IEngineeringRecords
{
    Task<PageResult<EngineeringEntry>> ListAsync(RecordScope scope,string kind,DirectoryFilters filters,CancellationToken ct);
    Task<ProjectHandoverPackage?> HandoverPackageAsync(RecordScope scope,Guid projectId,CancellationToken ct);
    Task<PilotEvidenceReport?> PilotReportAsync(RecordScope scope,Guid projectId,CancellationToken ct);
    Task<EngineeringEntry?> FindAsync(RecordScope scope,string kind,Guid id,CancellationToken ct);
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor,string kind,CreateEngineeringRecord r,CancellationToken ct);
    Task<JointCalibrationReceipt> RecordCalibrationAsync(SessionPrincipal actor,Guid modelId,RecordJointCalibration request,CancellationToken ct);
    Task<VirtualRehearsalReceipt> RunRehearsalAsync(SessionPrincipal actor,Guid projectId,RunVirtualRehearsal request,CancellationToken ct);
    Task<SavedIdentity> ImportSimvoraResultAsync(SessionPrincipal actor,ValidatedResultManifest manifest,CancellationToken ct);
    Task<SavedIdentity> ImportResultAsync(SessionPrincipal actor,ImportResultManifest request,CancellationToken ct);
    Task<SavedIdentity> EditAsync(SessionPrincipal actor,string kind,Guid id,EditEngineeringRecord r,CancellationToken ct);
    Task<SavedIdentity> ReviewAsync(SessionPrincipal actor,string kind,Guid id,ReviewEngineeringRecord r,CancellationToken ct);
    Task<SavedIdentity> LinkTestCaseAsync(SessionPrincipal actor,Guid validationId,LinkValidationCase request,CancellationToken ct);
    Task<ReusedBomReceipt> ReuseChecklistAsync(SessionPrincipal actor,Guid targetId,ReuseReviewedBom r,CancellationToken ct);
    Task<ReusedBomReceipt> ReuseBomAsync(SessionPrincipal actor,Guid targetId,ReuseReviewedBom r,CancellationToken ct);
    Task<SavedIdentity> RetireAsync(SessionPrincipal actor,string kind,Guid id,ChangeEquipmentProfile r,CancellationToken ct);
}
