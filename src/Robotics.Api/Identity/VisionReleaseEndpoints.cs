using Microsoft.AspNetCore.Mvc;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Identity;

public static class VisionReleaseEndpoints
{
    public static void MapVisionReleases(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/vision-releases")
            .RequireAuthorization(Permissions.RegistryRead,Permissions.EngineeringManage);
        group.AddEndpointFilter(async(ctx,next)=>
        {
            var actor=VerifiedSession(ctx.HttpContext);
            return actor.IsPartner||actor.IsService?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/",async(HttpContext ctx,IVisionReleases registry,CancellationToken ct)=>
        {
            var r=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            return Results.Ok(await registry.ListAsync(VerifiedSession(ctx),new(r.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?r.SortBy:null,r.Status),ct));
        });
        group.MapGet("/{id:guid}",async(Guid id,HttpContext ctx,IVisionReleases registry,CancellationToken ct)=>
        {
            var row=await registry.FindAsync(VerifiedSession(ctx),id,ct);
            return row is null?Results.NotFound():Results.Ok(row);
        });
        group.MapGet("/{id:guid}/selection",async(Guid id,HttpContext ctx,IVisionReleases registry,CancellationToken ct)=>
            Results.Ok(await registry.SelectionAsync(VerifiedSession(ctx),id,ct)));
        group.MapPost("/",async(SaveVisionRelease r,HttpContext ctx,IVisionReleases registry,CancellationToken ct)=>
        {
            var row=await registry.SaveAsync(VerifiedSession(ctx),null,r,ct);
            return Results.Created("/api/v1/vision-releases/"+row.Id,row);
        }).WithMetadata(new RequestSizeLimitAttribute(64*1024));
        group.MapPut("/{id:guid}",async(Guid id,SaveVisionRelease r,HttpContext ctx,IVisionReleases registry,CancellationToken ct)=>
            Results.Ok(await registry.SaveAsync(VerifiedSession(ctx),id,r,ct))).WithMetadata(new RequestSizeLimitAttribute(64*1024));
        group.MapPost("/{id:guid}/transition",async(Guid id,VisionTransition r,HttpContext ctx,IVisionReleases registry,CancellationToken ct)=>
            Results.Ok(await registry.TransitionAsync(VerifiedSession(ctx),id,r,ct))).WithMetadata(new RequestSizeLimitAttribute(8*1024));
    }
}
