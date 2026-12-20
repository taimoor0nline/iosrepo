using Robotics.Application.Assets;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Identity;

public static class AssetManagementEndpoints
{
    public static void MapAssetManagement(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/assets").RequireAuthorization(Permissions.RegistryRead,Permissions.IdentityManage);
        group.AddEndpointFilter(async(ctx,next)=>
        {
            var actor=VerifiedSession(ctx.HttpContext);
            return actor.IsPartner||actor.IsService?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapPost("/",async(CreateAsset request,HttpContext ctx,IAssetManagement management,CancellationToken ct)=>
        {
            var created=await management.CreateAsync(VerifiedSession(ctx),request,ct);
            return Results.Created("/api/v1/assets/"+created.Id,created);
        });
        group.MapPut("/{id:guid}",async(Guid id,EditAsset request,HttpContext ctx,IAssetManagement management,CancellationToken ct)=>
            Results.Ok(await management.EditAsync(VerifiedSession(ctx),id,request,ct)));
        group.MapPut("/{id:guid}/location",async(Guid id,AssignAssetLocation request,HttpContext ctx,IAssetManagement management,CancellationToken ct)=>
            Results.Ok(await management.AssignLocationAsync(VerifiedSession(ctx),id,request,ct)));
        group.MapPost("/{id:guid}/archive",async(Guid id,ArchiveAsset request,HttpContext ctx,IAssetManagement management,CancellationToken ct)=>
            Results.Ok(await management.ArchiveAsync(VerifiedSession(ctx),id,request,ct)));
    }
}
