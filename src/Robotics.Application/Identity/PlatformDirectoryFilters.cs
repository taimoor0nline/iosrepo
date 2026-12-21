using Robotics.Application.Workspaces;

namespace Robotics.Application.Identity;

public sealed partial record DirectoryFilters
{
    public IOrderedQueryable<PlatformWorkspace> PlatformWorkspaces(IQueryable<PlatformWorkspace> scoped)
    {
        if (Status is not null) throw new ArgumentException("Workspace status is not a filter.", nameof(Status));
        var rows = Audit(scoped);
        if (Query.Search?.ToLowerInvariant() is { } term)
            rows = rows.Where(r => r.OrganizationName.ToLower().Contains(term) || r.WorkspaceName.ToLower().Contains(term)
                || r.OrganizationId.ToString().Contains(term) || r.Id.ToString().Contains(term));
        var ordered = SortBy switch
        {
            null or "organizationName" => Sort(rows, r => r.OrganizationName),
            "workspaceName" => Sort(rows, r => r.WorkspaceName),
            _ => SortAudit(rows)
        };
        return ordered.ThenBy(r => r.OrganizationId);
    }
}
