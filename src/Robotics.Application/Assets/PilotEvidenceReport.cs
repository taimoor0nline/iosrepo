namespace Robotics.Application.Assets;

// A scoped documentation snapshot, explicitly not an equipment readiness verdict.
public sealed record PilotGate(string Category,long ReviewedPass,long ReviewedOther,long Draft,long Retired);
public sealed record PilotValidationGroup(string Category,string? EvidenceSource,string Lifecycle,string Outcome,long Count);
public sealed record PilotEvidenceReport(int SchemaVersion,string ReportKind,DateTimeOffset GeneratedAt,Guid ProjectId,string ProjectCode,
    string ProjectLifecycle,Guid ProfileId,Guid ProfileRevision,string ProfileLifecycle,Guid AssetId,PilotGate[] Gates,
    PilotValidationGroup[] ValidationGroups)
{
    public string PhysicalAcceptance => "not-established-by-report";
}
public static class PilotEvidenceRequirements
{
    public static IReadOnlyList<string> IndependentReviewCategories {get;}=Array.AsReadOnly(new[]{
        "owner-authorization","oem-interface-review","hazard-assessment","isolation-plan","protective-function-review","operator-qualification","site-security-review"});
    public static IReadOnlyList<string> Categories {get;}=Array.AsReadOnly(new[]{"inspection","installation","commissioning","risk-review"}.Concat(IndependentReviewCategories).ToArray());
}
