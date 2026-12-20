using Robotics.Api.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;
namespace Robotics.Api.Edge;
public static class RetentionEndpoints
{
    public static void MapRetention(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/telemetry-retention").RequireAuthorization(Permissions.RegistryRead).RequireAuthorization(Permissions.IdentityManage);
        group.AddEndpointFilter(async(ctx,next)=>{
            var actor=VerifiedSession(ctx.HttpContext);return actor.IsPartner||actor.IsService?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/capacity",async(HttpContext ctx,IConfiguration settings,ITelemetryCapacity service,CancellationToken ct)=>
            Results.Ok(await service.ReadAsync(VerifiedSession(ctx).Scope,settings.GetValue<bool>("Retention:ScheduledPurgeEnabled"),ct)));
        group.MapGet("/status",(IConfiguration settings)=>Results.Ok(new {workerEnabled=settings.GetValue<bool>("Retention:ScheduledPurgeEnabled")}));
        group.MapGet("/",async(HttpContext ctx,ITelemetryRetention service,CancellationToken ct)=>{
            var r=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);return Results.Ok(await service.ListAsync(VerifiedSession(ctx).Scope,new(r.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?r.SortBy:null,r.Status),ct));
        });
        group.MapPost("/",async(CreateRetentionPolicy r,HttpContext ctx,ITelemetryRetention service,CancellationToken ct)=>Results.Ok(await service.CreateAsync(VerifiedSession(ctx),r,ct)));
        group.MapPut("/{id:guid}",async(Guid id,EditRetentionPolicy r,HttpContext ctx,ITelemetryRetention service,CancellationToken ct)=>Results.Ok(await service.EditAsync(VerifiedSession(ctx),id,r,ct)));
        group.MapPut("/{id:guid}/schedule",async(Guid id,ConfigureRetentionSchedule r,HttpContext ctx,ITelemetryRetention service,CancellationToken ct)=>Results.Ok(await service.ConfigureScheduleAsync(VerifiedSession(ctx),id,r,ct)));
        group.MapGet("/{id:guid}/preview",async(Guid id,HttpContext ctx,ITelemetryRetention service,CancellationToken ct)=>Results.Ok(await service.PreviewAsync(VerifiedSession(ctx).Scope,id,ct)));
        group.MapPost("/{id:guid}/purge",async(Guid id,PurgeRetention r,HttpContext ctx,ITelemetryRetention service,CancellationToken ct)=>Results.Ok(await service.PurgeAsync(VerifiedSession(ctx),id,r,ct)));
    }
}
