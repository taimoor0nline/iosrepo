using Robotics.Api.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;
namespace Robotics.Api.Edge;
public static class AdvisoryEndpoints
{
    public static void MapAdvisoryMonitoring(this WebApplication app){
        var group=app.MapGroup("/api/v1/advisories").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(async(ctx,next)=>{
            var actor=VerifiedSession(ctx.HttpContext);return actor.IsPartner||actor.IsService?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        DirectoryFilters Filters(HttpContext ctx){
            var r=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);return new(r.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?r.SortBy:null,r.Status);
        }
        group.MapGet("/rules",async(HttpContext ctx,IAdvisoryMonitoring records,CancellationToken ct)=>Results.Ok(await records.RulesAsync(VerifiedSession(ctx).Scope,Filters(ctx),ct)));
        group.MapGet("/events",async(HttpContext ctx,IAdvisoryMonitoring records,CancellationToken ct)=>Results.Ok(await records.EventsAsync(VerifiedSession(ctx).Scope,Filters(ctx),ct)));
        var admin=group.MapGroup("").RequireAuthorization(Permissions.AdvisoryManage);
        admin.MapGet("/approved-channels", async (HttpContext ctx, IChannelRegistry channels, CancellationToken ct) =>
        {
            // Only approved choices are needed here. Gateway configuration stays in channel administration.
            var query = ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query).ParseCommon();
            var page = await channels.ListAsync(VerifiedSession(ctx).Scope, new(query, "code", "approved"), ct);
            return Results.Ok(new {
                Items = page.Items.Select(x => new { x.Id, x.Code, x.Name, x.Unit }),
                page.Page, page.PageSize, page.TotalCount, UnfilteredCount = page.TotalCount
            });
        });
        admin.MapPost("/rules",async(CreateAdvisoryRule r,HttpContext ctx,IAdvisoryMonitoring records,CancellationToken ct)=>{
            var row=await records.CreateAsync(VerifiedSession(ctx),r,ct);return Results.Ok(row);
        });
        admin.MapPost("/rules/{id:guid}/retire",async(Guid id,RetireAdvisory r,HttpContext ctx,IAdvisoryMonitoring records,CancellationToken ct)=>Results.Ok(await records.RetireAsync(VerifiedSession(ctx),id,r,ct)));
        admin.MapPost("/events/{id:guid}/acknowledge",async(Guid id,AcknowledgeAdvisory r,HttpContext ctx,IAdvisoryMonitoring records,CancellationToken ct)=>Results.Ok(await records.AcknowledgeAsync(VerifiedSession(ctx),id,r,ct)));
        admin.MapPost("/events/{id:guid}/notify-self",async(Guid id,HttpContext ctx,IAdvisoryMonitoring records,CancellationToken ct)=>Results.Ok(await records.NotifySelfAsync(VerifiedSession(ctx),id,ct)));
    }
}
