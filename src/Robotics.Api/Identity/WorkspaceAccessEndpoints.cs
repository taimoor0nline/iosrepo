using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Identity;

internal static class WorkspaceAccessEndpoints
{
    internal sealed record SwitchRequest(Guid Id);

    internal static void MapWorkspaceAccess(this RouteGroupBuilder group)
    {
        var access = group.MapGroup("/workspaces").RequireAuthorization();
        access.MapGet("", async (HttpContext context, IWorkspaceAccess service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ListAsync(VerifiedSession(context), ct));
        });
        access.MapPost("/link", async (LinkWorkspaceRequest request, HttpContext context, IWorkspaceAccess service, CancellationToken ct) =>
        {
            await service.LinkAsync(VerifiedSession(context), request, ct);
            return Results.NoContent();
        }).RequireRateLimiting("login");
        access.MapPost("/switch", async (SwitchRequest request, HttpContext context, IWorkspaceAccess service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.SwitchAsync(VerifiedSession(context), request.Id, ct));
        });
        access.MapDelete("/{id:guid}", async (Guid id, HttpContext context, IWorkspaceAccess service, CancellationToken ct) =>
        {
            await service.UnlinkAsync(VerifiedSession(context), id, ct);
            return Results.NoContent();
        });
    }
}
