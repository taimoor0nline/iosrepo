using Robotics.Api.Identity;
using Robotics.Application.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Lists;
using Robotics.Application.Integrations;
using static Robotics.Api.Identity.SessionAuthenticationHandler;
namespace Robotics.Api.Integrations;
public static class AssetHandoffEndpoints
{
    public static void MapAssetHandoff(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/integrations").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(async(ctx,next)=>{
            var actor=VerifiedSession(ctx.HttpContext);return actor.IsService||actor.IsPartner?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/external-references",async(HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>{
            var r=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);return Results.Ok(await handoff.ListAsync(VerifiedSession(ctx).Scope,new(r.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?r.SortBy:null,r.Status),ct));
        });
        group.MapGet("/handoff/assets/{id:guid}",async(Guid id,HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>{
            var row=await handoff.ExportAsync(VerifiedSession(ctx).Scope,id,ct);return row is null?Results.NotFound():Results.Ok(row);
        });
        group.MapGet("/handoff/assets/{id:guid}/capture",async(Guid id,HttpContext ctx,IAssetHandoff handoff,IObservationStore observations,CommercialCapturePolicy policy,ICaptureUsage usage,CancellationToken ct)=>{
            var actor=VerifiedSession(ctx);var q=ctx.Request.Query;
            if(q.Count!=3||q.Any(k=>k.Value.Count!=1||k.Key is not ("channelId" or "observedFrom" or "observedToExclusive"))||
                !Guid.TryParse(q["channelId"],out var channelId)||channelId==Guid.Empty)
                throw new ArgumentException("Specify one approved asset channel and both explicit UTC capture bounds.");
            var entitlement=await policy.CheckAsync(actor.Scope,ct);
            if(entitlement==CaptureEntitlement.Denied)return Results.Problem(statusCode:403,title:"Simulation capture is not entitled for this workspace.");
            if(entitlement==CaptureEntitlement.Unavailable)return Results.Problem(statusCode:503,title:"Simulation capture entitlement cannot currently be verified.");
            var metadata=await handoff.ExportAsync(actor.Scope,id,ct);
            if(metadata is null)return Results.NotFound();
            var channel=metadata.Channels.SingleOrDefault(x=>x.Id==channelId);
            if(channel is null)return Results.NotFound();
            var range=new DateRange(ObservationTime.Parse(q["observedFrom"]),ObservationTime.Parse(q["observedToExclusive"]));
            var recording=await observations.ExportAsync(actor.Scope,channelId,range,ct);
            if(recording.Entries.Length==0)throw new ArgumentException("No observations exist within the selected capture range.");
            if(recording.Entries.Any(x=>x.Observation.AssetId!=id||x.Observation.ApprovedRevision!=channel.ApprovedRevision||
                x.Observation.SourceKind!=channel.SourceKind||x.Observation.Unit!=channel.Unit))
                throw new ArgumentException("Recording does not match the captured approved channel revision.");
            await usage.RecordAsync(actor,id,channelId,channel.SourceKind,recording.Entries.Length,ct);
            return Results.Ok(new SimulationCapture(1,"offline-simulation-capture",recording.CapturedAt,metadata,recording));
        });
        var admin=group.MapGroup("/external-references").RequireAuthorization(Permissions.IdentityManage);
        admin.MapPost("/",async(CreateExternalReference r,HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>Results.Ok(await handoff.CreateAsync(VerifiedSession(ctx),r,ct)));
        admin.MapPut("/{id:guid}",async(Guid id,EditExternalReference r,HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>Results.Ok(await handoff.EditAsync(VerifiedSession(ctx),id,r,ct)));
        admin.MapPost("/{id:guid}/retire",async(Guid id,ExternalReferenceVersion r,HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>Results.Ok(await handoff.RetireAsync(VerifiedSession(ctx),id,r,ct)));
    }
}
