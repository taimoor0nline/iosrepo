using Robotics.Application.Assets;

namespace Robotics.Application.Identity;

public sealed partial record DirectoryFilters
{
    public IOrderedQueryable<VisionReleaseEntry> Vision(IQueryable<VisionReleaseEntry> scoped)
    {
        var rows = Audit(scoped);
        if (Status is not null)
        {
            if (!VisionReleaseRules.States.Contains(Status, StringComparer.Ordinal)) throw new ArgumentException("Invalid release status.");
            rows = rows.Where(x => x.Status == Status);
        }
        if (Query.Search?.ToLowerInvariant() is {} s)
            rows = rows.Where(x => x.ReleaseReference.ToLower().Contains(s) || x.ProjectCode.ToLower().Contains(s) ||
                x.ModelId.ToLower().Contains(s) || x.ModelVersion.ToLower().Contains(s) || x.CameraId.ToLower().Contains(s));
        return SortBy switch
        {
            null or "releaseReference" => Sort(rows,x=>x.ReleaseReference),
            "projectCode" => Sort(rows,x=>x.ProjectCode),
            "modelId" => Sort(rows,x=>x.ModelId),
            "modelVersion" => Sort(rows,x=>x.ModelVersion),
            "cameraId" => Sort(rows,x=>x.CameraId),
            "revision" => Sort(rows,x=>x.Revision),
            "status" => Sort(rows,x=>x.Status),
            "validUntil" => Sort(rows,x=>x.ValidUntil),
            _ => SortAudit(rows)
        };
    }
}
