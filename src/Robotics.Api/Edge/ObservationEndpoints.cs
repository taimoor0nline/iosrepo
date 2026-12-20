using Robotics.Api.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Edge;

public static class ObservationEndpoints
{
    public static void MapObservationHistory(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/observations").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        async Task<IResult> Capture(HttpContext ctx,IObservationStore store,CancellationToken ct,bool export)
        {
            var principal=VerifiedSession(ctx);
            if(principal.IsService||principal.IsPartner) return Results.Forbid();
            var q=ctx.Request.Query;
            if(q.Count!=3||q.Any(k=>k.Value.Count!=1||k.Key is not ("channelId" or "observedFrom" or "observedToExclusive"))||
                !Guid.TryParse(q["channelId"],out var id)||id==Guid.Empty)
                throw new ArgumentException("Specify one channel and both UTC recording bounds.");
            var range=new DateRange(ObservationTime.Parse(q["observedFrom"]),ObservationTime.Parse(q["observedToExclusive"]));
            return Results.Ok(export?await store.ExportAsync(principal.Scope,id,range,ct):await store.RecordAsync(principal.Scope,id,range,ct));
        }
        group.MapGet("/trend",async(HttpContext ctx,IObservationStore store,CancellationToken ct)=>{
            var principal=VerifiedSession(ctx);
            if(principal.IsService||principal.IsPartner)return Results.Forbid();
            var q=ctx.Request.Query;
            if(q.Count!=4||q.Any(k=>k.Value.Count!=1||k.Key is not ("channelId" or "observedFrom" or "observedToExclusive" or "bucketMinutes"))||
                !Guid.TryParse(q["channelId"],out var id)||id==Guid.Empty||!int.TryParse(q["bucketMinutes"],out var minutes))
                throw new ArgumentException("Specify one channel, both UTC bounds and a supported bucket size.");
            TelemetryTrends.ValidateBucket(minutes);
            var range=new DateRange(ObservationTime.Parse(q["observedFrom"]),ObservationTime.Parse(q["observedToExclusive"]));
            return Results.Ok(TelemetryTrends.Create(await store.ExportAsync(principal.Scope,id,range,ct),minutes));
        });
        group.MapGet("/recording",(HttpContext ctx,IObservationStore store,CancellationToken ct)=>Capture(ctx,store,ct,false));
        group.MapGet("/export",(HttpContext ctx,IObservationStore store,CancellationToken ct)=>Capture(ctx,store,ct,true));
        group.MapGet("/",async(HttpContext ctx,IObservationStore store,CancellationToken ct)=>
        {
            var principal=VerifiedSession(ctx);
            // External and service grants for this new resource are intentionally denied until separately reviewed.
            if(principal.IsService||principal.IsPartner) return Results.Forbid();
            var q=ctx.Request.Query;
            string? Param(string k)=>!q.TryGetValue(k,out var vals)?null:
                vals.Count==1?vals[0]:throw new ArgumentException("Duplicate query parameter.");
            Guid? channel=Param("channelId") is { } id?
                Guid.TryParse(id,out var value)&&value!=Guid.Empty?value:throw new ArgumentException("Invalid channel identifier."):null;
            DateTimeOffset? Date(string k)=>Param(k) is { } text?ObservationTime.Parse(text):null;
            var request=ProtectedRegistryEndpoints.RequestFrom(q);
            var common=request.ParseCommon();
            if(common.Audit.Created?.From is not null||common.Audit.Created?.ToExclusive is not null||
                common.Audit.Updated?.From is not null||common.Audit.Updated?.ToExclusive is not null||
                common.Audit.CreatedBy is not null||common.Audit.UpdatedBy is not null)
                throw new ArgumentException("Observations use observedFrom and observedToExclusive, not actor or edit filters.");
            var filters=new ObservationFilters(common,channel,new DateRange(Date("observedFrom"),Date("observedToExclusive")),
                request.Status,Param("sortBy")??"observedAt",!q.ContainsKey("sortDirection")||common.Descending);
            return Results.Ok(await store.ReadAsync(principal.Scope,filters,ct));
        });
    }
}
