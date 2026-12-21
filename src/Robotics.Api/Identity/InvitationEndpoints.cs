using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Identity;

public static class InvitationEndpoints
{
    public static void MapInvitationEndpoints(this WebApplication app)
    {
        const string path = "/api/v1/identity/invitations";
        var group = app.MapGroup(path);
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        var manage = group.MapGroup("").RequireAuthorization(Permissions.InvitationManage);
        manage.MapGet("/", async (HttpContext ctx, IWorkspaceInvitations service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(VerifiedSession(ctx), DirectoryEndpoints.Filters(ctx), ct)));
        manage.MapGet("/options", async (HttpContext ctx, IWorkspaceInvitations service, CancellationToken ct) =>
            Results.Ok(await service.OptionsAsync(VerifiedSession(ctx), DirectoryEndpoints.Filters(ctx).Query, ct)));
        manage.MapPost("/", async (HttpContext ctx, CreateInvitation request, IWorkspaceInvitations service, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var invitation = await service.IssueAsync(VerifiedSession(ctx), request, ct);
            return Results.Created(path, invitation);
        });
        manage.MapPost("/{id:guid}/revoke", async (HttpContext ctx, Guid id, RevokeInvitation request,
            IWorkspaceInvitations service, CancellationToken ct) =>
        {
            await service.RevokeAsync(VerifiedSession(ctx), id, request.Version, ct);
            return Results.NoContent();
        });
        group.MapPost("/accept", async (HttpContext ctx, AcceptInvitation request,
            IWorkspaceInvitations service, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            await service.AcceptAsync(request, ct);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("invitation-accept");
    }
}
