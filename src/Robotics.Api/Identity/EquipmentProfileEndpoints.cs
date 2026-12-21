using Robotics.Application.Assets;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Identity;

public static class EquipmentProfileEndpoints
{
    public static void MapEquipmentProfiles(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/equipment-profiles").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(async(ctx,next)=>
        {
            var principal=VerifiedSession(ctx.HttpContext);
            return principal.IsService||principal.IsPartner?Results.Forbid():await next(ctx);
        });
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/",async(HttpContext ctx,IEquipmentProfiles profiles,CancellationToken ct)=>
        {
            var request=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            var filters=new DirectoryFilters(request.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?request.SortBy:null,request.Status);
            return Results.Ok(await profiles.ListAsync(VerifiedSession(ctx).Scope,filters,ct));
        });
        group.MapGet("/{id:guid}",async(Guid id,HttpContext ctx,IEquipmentProfiles profiles,CancellationToken ct)=>
        {
            var row=await profiles.FindAsync(VerifiedSession(ctx).Scope,id,ct);
            return row is null?Results.NotFound():Results.Ok(row);
        });
        group.MapGet("/{id:guid}/oem",async(Guid id,HttpContext ctx,IOemRegistry registry,CancellationToken ct)=>
            Results.Ok(await registry.ReadAsync(VerifiedSession(ctx),id,ct)));
        group.MapGet("/{id:guid}/oem/export",async(Guid id,HttpContext ctx,IOemRegistry registry,CancellationToken ct)=>
            Results.Ok(await registry.ExportAsync(VerifiedSession(ctx),id,ct)));
        var admin=group.MapGroup("").RequireAuthorization(Permissions.EngineeringManage);
        admin.MapPost("/{id:guid}/oem",async(Guid id,OemChange change,HttpContext ctx,IOemRegistry registry,CancellationToken ct)=>
            Results.Ok(await registry.ChangeAsync(VerifiedSession(ctx),id,change,ct)))
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(256*1024));
        admin.MapPost("/",async(CreateEquipmentProfile r,HttpContext ctx,IEquipmentProfiles profiles,CancellationToken ct)=>
        {
            var row=await profiles.CreateAsync(VerifiedSession(ctx),r,ct);
            return Results.Created("/api/v1/equipment-profiles/"+row.Id,row);
        });
        admin.MapPost("/{id:guid}/reuse",async(Guid id,ReuseEquipmentProfile r,HttpContext ctx,IEquipmentProfiles profiles,CancellationToken ct)=>Results.Ok(await profiles.ReuseAsync(VerifiedSession(ctx),id,r,ct)));
        admin.MapPut("/{id:guid}",async(Guid id,EditEquipmentProfile r,HttpContext ctx,IEquipmentProfiles profiles,CancellationToken ct)=>Results.Ok(await profiles.EditAsync(VerifiedSession(ctx),id,r,ct)));
        admin.MapPost("/{id:guid}/approve",async(Guid id,ApproveEquipmentProfile r,HttpContext ctx,IEquipmentProfiles profiles,CancellationToken ct)=>Results.Ok(await profiles.ApproveAsync(VerifiedSession(ctx),id,r,ct)));
        admin.MapPost("/{id:guid}/retire",async(Guid id,ChangeEquipmentProfile r,HttpContext ctx,IEquipmentProfiles profiles,CancellationToken ct)=>Results.Ok(await profiles.RetireAsync(VerifiedSession(ctx),id,r,ct)));
    }
}
