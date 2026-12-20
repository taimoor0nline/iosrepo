using Robotics.Api.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Edge;

public static class ChannelEndpoints
{
    public static void MapChannels(this WebApplication app)
    {
        var admin=app.MapGroup("/api/v1/channels").RequireAuthorization(Permissions.IdentityManage);
        admin.AddEndpointFilter(async(ctx,next)=>
        {
            var principal=VerifiedSession(ctx.HttpContext);
            return principal.IsService||principal.IsPartner?Results.Forbid():await next(ctx);
        });
        admin.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        admin.MapGet("/",async(HttpContext ctx,IChannelRegistry registry,CancellationToken ct)=>
        {
            var request=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            var filters=new DirectoryFilters(request.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?request.SortBy:null,request.Status);
            return Results.Ok(await registry.ListAsync(VerifiedSession(ctx).Scope,filters,ct));
        });
        admin.MapGet("/{id:guid}",async(Guid id,HttpContext ctx,IChannelRegistry registry,CancellationToken ct)=>
        {
            var row=await registry.FindAsync(VerifiedSession(ctx).Scope,id,ct);
            return row is null?Results.NotFound():Results.Ok(row);
        });
        admin.MapPost("/",async(CreateChannel request,HttpContext ctx,IChannelRegistry registry,CancellationToken ct)=>
        {
            var row=await registry.CreateAsync(VerifiedSession(ctx),request,ct);
            return Results.Created("/api/v1/channels/"+row.Id,row);
        });
        admin.MapPost("/{id:guid}/reuse",async(Guid id,ReuseChannelTemplate request,HttpContext ctx,IChannelRegistry registry,CancellationToken ct)=>Results.Ok(await registry.ReuseAsync(VerifiedSession(ctx),id,request,ct)));
        admin.MapPost("/{id:guid}/approve",async(Guid id,ApproveChannel request,HttpContext ctx,IChannelRegistry registry,CancellationToken ct)=>
            Results.Ok(await registry.ApproveAsync(VerifiedSession(ctx),id,request,ct)));
        admin.MapPost("/{id:guid}/retire",async(Guid id,EdgeVersion request,HttpContext ctx,IChannelRegistry registry,CancellationToken ct)=>
            Results.Ok(await registry.RetireAsync(VerifiedSession(ctx),id,request,ct)));
    }
}
