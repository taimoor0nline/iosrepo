using Robotics.Application.Assets;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;
namespace Robotics.Api.Identity;
public static class RobotModelEndpoints
{
    public static void MapRobotModels(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/robot-models").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(async(ctx,next)=>{
            var actor=VerifiedSession(ctx.HttpContext);return actor.IsService||actor.IsPartner?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/{id:guid}/structure",async(Guid id,HttpContext ctx,IRobotModels models,CancellationToken ct)=>{
            var row=await models.FindAsync(VerifiedSession(ctx).Scope,id,ct);return row is null?Results.NotFound():Results.Ok(row);
        });
        group.MapPost("/{id:guid}/structure",async(Guid id,AttachUrdf r,HttpContext ctx,IRobotModels models,CancellationToken ct)=>Results.Ok(await models.AttachAsync(VerifiedSession(ctx),id,r,ct))).RequireAuthorization(Permissions.EngineeringManage);
    }
}
