namespace Robotics.Application.Assets;

// A scoped documentation snapshot, explicitly not an equipment readiness verdict.
public sealed record PilotGate(string Category,long ReviewedPass,long ReviewedOther,long Draft,long Retired);
public sealed record PilotValidationGroup(string Category,string? EvidenceSource,string Lifecycle,string Outcome,long Count);
public sealed record PilotCaseCoverage(string Category,long Draft,long Retired,long ReviewedWithoutResult,long ReviewedPassOnly,long ReviewedOther);
public sealed record PilotEvidenceReport(int SchemaVersion,string ReportKind,DateTimeOffset GeneratedAt,Guid ProjectId,string ProjectCode,
    string ProjectLifecycle,string Industry,Guid ProfileId,Guid ProfileRevision,string ProfileLifecycle,Guid AssetId,PilotGate[] Gates,
    PilotValidationGroup[] ValidationGroups,PilotCaseCoverage[] CaseCoverage)
{
    public string PhysicalAcceptance => "not-established-by-report";
}
public static class PilotEvidenceRequirements
{
    private static readonly string[] General={"inspection","installation","commissioning","risk-review",
        "owner-authorization","oem-interface-review","hazard-assessment","isolation-plan","protective-function-review","operator-qualification","site-security-review"};
    private static readonly string[] Mobile={"mobile-platform-review","hydraulic-isolation-review","field-communications-review","operational-envelope-review"};
    private static readonly string[] Manufacturing={"process-interface-review","customer-handover-review"};
    private static readonly string[] OilGas={"process-interface-review","hazardous-area-review","customer-handover-review"};
    public static IReadOnlyList<string> Industries {get;}=Array.AsReadOnly(new[]{"general","construction","mining","manufacturing","oil-gas"});
    public static IReadOnlyList<string> Categories {get;}=Array.AsReadOnly(General.Concat(Mobile).Concat(Manufacturing).Concat(OilGas).Distinct().ToArray());
    public static IReadOnlyList<string> IndependentReviewCategories {get;}=Array.AsReadOnly(Categories.Skip(4).ToArray());
    public static string[] ForIndustry(string? industry)=>General.Concat(industry switch {
        "construction" or "mining"=>Mobile.Concat(new[]{"customer-handover-review"}),
        "manufacturing"=>Manufacturing,
        "oil-gas"=>OilGas,
        _=>Array.Empty<string>()
    }).ToArray();
}
