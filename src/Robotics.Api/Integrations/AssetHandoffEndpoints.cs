using Robotics.Api.Identity;
using Robotics.Application.Identity;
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
        var admin=group.MapGroup("/external-references").RequireAuthorization(Permissions.IdentityManage);
        admin.MapPost("/",async(CreateExternalReference r,HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>Results.Ok(await handoff.CreateAsync(VerifiedSession(ctx),r,ct)));
        admin.MapPut("/{id:guid}",async(Guid id,EditExternalReference r,HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>Results.Ok(await handoff.EditAsync(VerifiedSession(ctx),id,r,ct)));
        admin.MapPost("/{id:guid}/retire",async(Guid id,ExternalReferenceVersion r,HttpContext ctx,IAssetHandoff handoff,CancellationToken ct)=>Results.Ok(await handoff.RetireAsync(VerifiedSession(ctx),id,r,ct)));
    }
}
