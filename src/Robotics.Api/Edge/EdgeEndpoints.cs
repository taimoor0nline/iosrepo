using Microsoft.AspNetCore.Mvc;
using Robotics.Api.Identity;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Edge;

public static class EdgeEndpoints
{
    internal static string? Credential(HttpContext context, string scheme)
    {
        if (!context.Request.Headers.TryGetValue("Authorization", out var values) || values.Count != 1 ||
            values[0] is not { } header || !header.StartsWith(scheme + " ", StringComparison.OrdinalIgnoreCase))
            return null;
        return header[(scheme.Length + 1)..];
    }

    public static void MapEdge(this WebApplication app)
    {
        app.MapGet("/api/v1/edge-management/settings", (HttpContext ctx, EdgeSettings settings) =>
        {
            var principal = VerifiedSession(ctx);
            return principal.IsPartner || principal.IsService ? Results.Forbid() : Results.Ok(new { enabled = settings.Enabled });
        }).RequireAuthorization(Permissions.IdentityManage);
        var admin = app.MapGroup("/api/v1/edge-management").RequireAuthorization(Permissions.IdentityManage);
        admin.AddEndpointFilter(async (ctx, next) =>
        {
            var principal = VerifiedSession(ctx.HttpContext);
            if (principal.IsService || principal.IsPartner) return Results.Forbid();
            if (!ctx.HttpContext.RequestServices.GetRequiredService<EdgeSettings>().Enabled)
                return Results.Problem(statusCode:503,title:"Edge service is disabled");
            return await next(ctx);
        });
        admin.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        admin.MapGet("/", async (HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
        {
            var request = ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            var filters = new DirectoryFilters(request.ParseCommon(),
                ctx.Request.Query.ContainsKey("sortBy") ? request.SortBy : null, request.Status);
            return Results.Ok(await registry.ListAsync(VerifiedSession(ctx).Scope, filters, ct));
        });
        admin.MapGet("/{id:guid}", async (Guid id, HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
        {
            var row = await registry.FindAsync(VerifiedSession(ctx).Scope,id,ct);
            return row is null ? Results.NotFound() : Results.Ok(row);
        });
        admin.MapPost("/", async (CreateEdge request, HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
        {
            var created = await registry.CreateAsync(VerifiedSession(ctx),request,ct);
            return Results.Created("/api/v1/edge-management/" + created.Id,created);
        });
        admin.MapPut("/{id:guid}", async (Guid id, EditEdge request, HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
            Results.Ok(await registry.RenameAsync(VerifiedSession(ctx),id,request,ct)));
        admin.MapPost("/{id:guid}/enrollment", async (Guid id, EdgeVersion request, HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
            Results.Ok(await registry.RenewAsync(VerifiedSession(ctx),id,request,ct)));
        admin.MapPost("/{id:guid}/revoke", async (Guid id, EdgeVersion request, HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
            Results.Ok(await registry.RevokeAsync(VerifiedSession(ctx),id,request,ct)));

        // These three endpoints do not authenticate browser/service sessions. They explicitly verify
        // purpose-bound, high-entropy edge credentials, and have no command or general API capability.
        var device = app.MapGroup("/api/v1/edge").AllowAnonymous().RequireRateLimiting("edge")
            .WithMetadata(new RequestSizeLimitAttribute(4096));
        device.AddEndpointFilter(async (ctx, next) =>
        {
            if (!ctx.HttpContext.RequestServices.GetRequiredService<EdgeSettings>().Enabled)
                return Results.Problem(statusCode:503,title:"Edge service is disabled");
            return await next(ctx);
        });
        device.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        device.MapPost("/enroll", async (HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
        {
            var credential = await registry.EnrollAsync(Credential(ctx,"EdgeEnrollment"),ct);
            return credential is null ? Results.Unauthorized() : Results.Ok(credential);
        });
        device.MapGet("/configuration", async (HttpContext ctx, IEdgeConfigurationReleases releases, CancellationToken ct) =>
        {
            var configuration = await releases.DownloadAsync(Credential(ctx,"Edge"),ct);
            return configuration is null ? Results.Unauthorized() : Results.Ok(configuration);
        });
        device.MapPost("/configuration/acknowledgement", async (EdgeDeploymentAcknowledgement request,
            HttpContext ctx, IEdgeConfigurationReleases releases, CancellationToken ct) =>
            (await releases.AcknowledgeAsync(Credential(ctx,"Edge"),request,ct)) switch
            {
                DeploymentAcknowledgementResult.Accepted => Results.NoContent(),
                DeploymentAcknowledgementResult.Unauthorized => Results.Unauthorized(),
                _ => Results.Problem(statusCode:409,title:"Configuration release or delivery is no longer current")
            });
        device.MapGet("/channels", async (HttpContext ctx, IChannelRegistry registry, CancellationToken ct) =>
        {
            var channels = await registry.DeviceChannelsAsync(Credential(ctx,"Edge"),ct);
            return channels is null ? Results.Unauthorized() : Results.Ok(channels);
        });
        device.MapPost("/observations", async (ObservationBatch batch, HttpContext ctx,IObservationStore store,CancellationToken ct) =>
        {
            var receipt = await store.IngestAsync(Credential(ctx,"Edge"),batch,ct);
            return receipt is null ? Results.Unauthorized() : Results.Ok(receipt);
        });
        device.MapPost("/heartbeat", async (EdgeHeartbeat request, HttpContext ctx, IEdgeRegistry registry, CancellationToken ct) =>
            (await registry.HeartbeatAsync(Credential(ctx,"Edge"),request,ct)) switch
            {
                HeartbeatResult.Accepted => Results.NoContent(),
                HeartbeatResult.Unauthorized => Results.Unauthorized(),
                _ => Results.Problem(statusCode:409,title:"Heartbeat sequence is not newer")
            });
    }
}
