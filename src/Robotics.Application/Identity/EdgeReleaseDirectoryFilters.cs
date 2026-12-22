using Robotics.Application.Edge;

namespace Robotics.Application.Identity;

public sealed partial record DirectoryFilters
{
    public IOrderedQueryable<EdgeReleaseEntry> EdgeReleases(IQueryable<EdgeReleaseEntry> scoped)
    {
        var rows=Audit(scoped);
        if(Status is not null)
        {
            if(Status is not ("pending" or "awaiting-acknowledgement" or "acknowledged" or "superseded" or "generation-ended" or "expired"))
                throw new ArgumentException("Invalid release status.");
            rows=rows.Where(x=>x.Status==Status);
        }
        if(Query.Search?.ToLowerInvariant() is {} s)
            rows=rows.Where(x=>x.GatewayCode.ToLower().Contains(s)||x.GatewayName.ToLower().Contains(s)||x.ApprovalReference.ToLower().Contains(s));
        return SortBy switch
        {
            null or "gatewayCode"=>Sort(rows,x=>x.GatewayCode),
            "gatewayName"=>Sort(rows,x=>x.GatewayName),
            "sequence"=>Sort(rows,x=>x.Sequence),
            "generation"=>Sort(rows,x=>x.Generation),
            "leaseHours"=>Sort(rows,x=>x.LeaseHours),
            "approvalReference"=>Sort(rows,x=>x.ApprovalReference),
            "status"=>Sort(rows,x=>x.Status),
            "acknowledgedAt"=>Sort(rows,x=>x.AcknowledgedAt),
            _=>SortAudit(rows)
        };
    }
}
