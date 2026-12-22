using Robotics.Api.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Edge;

public static class EdgeReleaseEndpoints
{
    public static void MapEdgeConfigurationReleases(this WebApplication app)
    {
        var admin=app.MapGroup("/api/v1/edge-releases").RequireAuthorization(Permissions.IdentityManage);
        admin.AddEndpointFilter(async(ctx,next)=>
        {
            var actor=VerifiedSession(ctx.HttpContext);
            if(actor.IsPartner||actor.IsService)return Results.Forbid();
            if(!ctx.HttpContext.RequestServices.GetRequiredService<EdgeSettings>().Enabled)
                return Results.Problem(statusCode:503,title:"Edge service is disabled");
            return await next(ctx);
        });
        admin.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        admin.MapGet("/",async(HttpContext ctx,IEdgeConfigurationReleases registry,CancellationToken ct)=>
        {
            var request=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            return Results.Ok(await registry.ListAsync(VerifiedSession(ctx),
                new(request.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?request.SortBy:null,request.Status),ct));
        });
        admin.MapGet("/{id:guid}",async(Guid id,HttpContext ctx,IEdgeConfigurationReleases registry,CancellationToken ct)=>
        {
            var row=await registry.FindAsync(VerifiedSession(ctx),id,ct);
            return row is null?Results.NotFound():Results.Ok(row);
        });
        admin.MapGet("/gateway/{id:guid}",async(Guid id,HttpContext ctx,IEdgeRegistry gateways,IEdgeConfigurationReleases registry,CancellationToken ct)=>
        {
            var actor=VerifiedSession(ctx);
            var gateway=await gateways.FindAsync(actor.Scope,id,ct);
            return gateway is null?Results.NotFound():Results.Ok(new{gatewayVersion=gateway.Version,release=await registry.LatestAsync(actor,id,ct)});
        });
        admin.MapPost("/",async(IssueEdgeRelease request,HttpContext ctx,IEdgeConfigurationReleases registry,CancellationToken ct)=>
        {
            var saved=await registry.IssueAsync(VerifiedSession(ctx),request,ct);
            return Results.Created("/api/v1/edge-releases/"+saved.Id,saved);
        });
    }
}
