using Robotics.Application.Identity;

namespace Robotics.Application.Assets;

public sealed record PilotChange(Guid ProjectVersion, Guid? Version, string Action, string Reference,
    string? CustomerReference = null, string? SupportReference = null);
public sealed record PilotEvent(string Action, string State, string Reference, Guid ActorId,
    DateTimeOffset OccurredAt, Guid Version);
public sealed record PilotWorkflow(Guid ProjectId, Guid ProjectVersion, Guid ProfileRevision, Guid? Version,
    string State, string? CustomerReference, string? SupportReference, string[] AllowedActions,
    string[] Blockers, PilotEvent[] History)
{
    public string PhysicalAcceptance => "not-established-by-workflow";
}

public interface IPilotWorkflow
{
    Task<PilotWorkflow> ReadAsync(SessionPrincipal actor, Guid projectId, CancellationToken ct);
    Task<SavedIdentity> ChangeAsync(SessionPrincipal actor, Guid projectId, PilotChange request, CancellationToken ct);
}

public static class PilotRules
{
    public static PilotChange Validate(PilotChange request)
    {
        if (request.ProjectVersion == Guid.Empty || request.Version == Guid.Empty)
            throw new ArgumentException("A current project and workflow version are required.");
        var reference = IdentityRules.Name(request.Reference, 120);
        if (request.Action == "register")
            return request with { Reference = reference, CustomerReference = IdentityRules.Name(request.CustomerReference!,120),
                SupportReference = IdentityRules.Name(request.SupportReference!,120) };
        if (request.CustomerReference is not null || request.SupportReference is not null)
            throw new ArgumentException("Customer and support references belong to registration.");
        return request with { Reference = reference };
    }

    public static string[] Blockers(PilotEvidenceReport report, bool currentProfile, bool verified, bool changed, bool assetAvailable=true)
    {
        var blockers = new List<string>();
        if (!assetAvailable) blockers.Add("asset-inactive");
        if (report.ProjectLifecycle != "reviewed") blockers.Add("project-review");
        if (!currentProfile || report.ProfileLifecycle != "approved") blockers.Add("profile-approval");
        foreach (var category in PilotEvidenceRequirements.ForIndustry(report.Industry))
            if (!report.Gates.Any(g=>g.Category==category && g.ReviewedPass>0 && g.ReviewedOther==0 && g.Draft==0))
                blockers.Add("checklist:"+category);
        foreach (var category in new[] { "bench", "hil", "site" })
            if (!report.CaseCoverage.Any(c=>c.Category==category && c.ReviewedPassOnly>0 && c.Draft==0 &&
                c.ReviewedWithoutResult==0 && c.ReviewedOther==0))
                blockers.Add("case:"+category);
        if (report.ValidationGroups.Any(v=>v.Lifecycle!="retired" && v.Outcome!="pass" && v.Count>0)
            || report.Gates.Any(g=>g.ReviewedOther>0)) blockers.Add("adverse-evidence");
        if (!verified) blockers.Add("unverified-evidence");
        if (changed) blockers.Add("evidence-changed");
        return blockers.ToArray();
    }

    public static string[] Allowed(string state, bool active, bool reviewed, bool independent, string[] blockers)
    {
        if (!active) return [];
        return state switch
        {
            "unregistered" when !blockers.Contains("asset-inactive") => ["register"],
            "onboarding" when reviewed && !blockers.Contains("asset-inactive") => ["deploy"],
            "deployed" or "returned" => blockers.Length==0 ? ["support","submit"] : ["support"],
            "support" => ["resolve"],
            "submitted" when independent && blockers.Length==0 => ["return","approve"],
            "submitted" => ["return"],
            "documented" => ["reopen"],
            _ => []
        };
    }

    public static string Next(string action) => action switch
    {
        "register" => "onboarding",
        "deploy" or "resolve" => "deployed",
        "support" => "support",
        "submit" => "submitted",
        "return" or "reopen" => "returned",
        "approve" => "documented",
        _ => throw new ArgumentException("Unknown pilot action.")
    };
}
