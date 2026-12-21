using Robotics.Api.Identity;
using Robotics.Application.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Integrations;
using Robotics.Application.Workspaces;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Workspaces;

public static class WorkspaceEndpoints
{
    public static void MapWorkspaceAdministration(this WebApplication app)
    {
        var group=app.MapGroup("/api/v1/workspace").RequireAuthorization(Permissions.IdentityManage);
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/commercial-status",async (ICommercialStatus commercial,HttpContext ctx,CancellationToken ct)=>
            Results.Ok(await commercial.ReadAsync(VerifiedSession(ctx).Scope,ct)));
        group.MapGet("/commercial-directory",async(ICommercialDirectory directory,HttpContext ctx,CancellationToken ct)=>{
            var actor=VerifiedSession(ctx);
            return actor.IsService||actor.IsPartner?Results.Forbid():Results.Ok(await directory.ReadAsync(actor.Scope,ct));
        });
        group.MapGet("/usage-reconciliation",async(ICommercialUsageDelivery delivery,HttpContext ctx,CancellationToken ct)=>{
            var actor=VerifiedSession(ctx);
            if(actor.IsService||actor.IsPartner)return Results.Forbid();
            var query=ctx.Request.Query;
            if(query.Count!=2||!query.TryGetValue("from",out var from)||from.Count!=1||
                !query.TryGetValue("to",out var to)||to.Count!=1)
                throw new ArgumentException("Provide only from and to UTC dates.");
            return Results.Ok(await delivery.ReconcileAsync(actor.Scope,UsageReconciliationRules.ParseDay(from[0]),
                UsageReconciliationRules.ParseDay(to[0]),ct));
        });
        group.MapGet("/usage-delivery",async(ICommercialUsageDelivery delivery,HttpContext ctx,CancellationToken ct)=>{
            var actor=VerifiedSession(ctx);
            return actor.IsService||actor.IsPartner?Results.Forbid():Results.Ok(await delivery.ReadAsync(actor.Scope,ct));
        });
        group.MapPost("/usage-delivery",async(ICommercialUsageDelivery delivery,HttpContext ctx,CancellationToken ct)=>{
            var actor=VerifiedSession(ctx);
            return actor.IsService||actor.IsPartner?Results.Forbid():Results.Ok(await delivery.SubmitAsync(actor,ct));
        }).RequireRateLimiting("commercial-sync");
        group.MapGet("/capture-usage",async(ICaptureUsage usage,HttpContext ctx,CancellationToken ct)=>{
            var principal=VerifiedSession(ctx);
            if(principal.IsService||principal.IsPartner)return Results.Forbid();
            var query=ctx.Request.Query;
            if(query.Count!=2||!query.TryGetValue("from",out var from)||from.Count!=1||!query.TryGetValue("toExclusive",out var to)||to.Count!=1)
                throw new ArgumentException("Explicit UTC from and toExclusive required.");
            return Results.Ok(await usage.ReadAsync(principal.Scope,ObservationTime.Parse(from.ToString()),ObservationTime.Parse(to.ToString()),ct));
        });
        group.MapGet("/context",async (IWorkspaceCatalog catalog,HttpContext ctx,CancellationToken ct)=>
        {
            var result=await catalog.ContextAsync(VerifiedSession(ctx).Scope,ct);
            return result is null ? Results.NotFound():Results.Ok(result);
        });
        group.MapPut("/context",async (RenameWorkspace request,IWorkspaceCatalog catalog,HttpContext ctx,CancellationToken ct)=>
            Results.Ok(await catalog.RenameAsync(VerifiedSession(ctx),request,ct)));
        group.MapGet("/{resource}",async (string resource,Guid? siteId,IWorkspaceCatalog catalog,HttpContext ctx,CancellationToken ct)=>
        {
            var query=ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            var filters=new DirectoryFilters(query.ParseCommon(),ctx.Request.Query.ContainsKey("sortBy")?query.SortBy:null,query.Status);
            var actor=VerifiedSession(ctx);
            // Picker only. Do not expose assets through catalog detail or mutation routes.
            if (resource=="site-assets" && !actor.HasPermission(Permissions.RegistryRead)) return Results.Forbid();
            var directory=resource=="site-assets" ? WorkspaceResource.SiteAssets : Resource(resource);
            return Results.Ok(await catalog.ListAsync(actor.Scope,directory,filters,ct,siteId));
        });
        group.MapGet("/{resource}/{id:guid}",async (string resource,Guid id,IWorkspaceCatalog catalog,HttpContext ctx,CancellationToken ct)=>
        {
            var result=await catalog.FindAsync(VerifiedSession(ctx).Scope,Resource(resource),id,ct);
            return result is null?Results.NotFound():Results.Ok(result);
        });
        group.MapPost("/{resource}",async (string resource,WorkspaceInput request,IWorkspaceCatalog catalog,HttpContext ctx,CancellationToken ct)=>
        {
            var result=await catalog.CreateAsync(VerifiedSession(ctx),Resource(resource),request,ct);
            return Results.Created($"/api/v1/workspace/{resource}/{result.Id}",result);
        });
        group.MapPut("/{resource}/{id:guid}",async (string resource,Guid id,WorkspaceInput request,IWorkspaceCatalog catalog,HttpContext ctx,CancellationToken ct)=>
            Results.Ok(await catalog.UpdateAsync(VerifiedSession(ctx),Resource(resource),id,request,ct)));
        group.MapDelete("/{resource}/{id:guid}",async (string resource,Guid id,Guid version,IWorkspaceCatalog catalog,HttpContext ctx,CancellationToken ct)=>
        {
            await catalog.DeleteAsync(VerifiedSession(ctx),Resource(resource),id,version,ct);
            return Results.NoContent();
        });
    }

    private static WorkspaceResource Resource(string name)=>name switch
    {
        "teams"=>WorkspaceResource.Teams,"customers"=>WorkspaceResource.Customers,"sites"=>WorkspaceResource.Sites,
        "locations"=>WorkspaceResource.Locations,"partners"=>WorkspaceResource.Partners,"team-members"=>WorkspaceResource.TeamMembers,
        "partner-accounts"=>WorkspaceResource.PartnerAccounts,"partner-sites"=>WorkspaceResource.PartnerSites,"core-bindings"=>WorkspaceResource.CoreBindings,
        _=>throw new KeyNotFoundException()
    };
}
