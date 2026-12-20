using Robotics.Api.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;
namespace Robotics.Api.Edge;
public static class FleetEndpoints
{
    public static void MapFleetOverview(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/fleet").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/",async(HttpContext ctx,IFleetOverview fleet,CancellationToken ct)=>{
            var actor=VerifiedSession(ctx);if(actor.IsService||actor.IsPartner)return Results.Forbid();
            var r=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            return Results.Ok(await fleet.ListAsync(actor.Scope,new(r.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?r.SortBy:null,r.Status),ct));
        });
    }
}
