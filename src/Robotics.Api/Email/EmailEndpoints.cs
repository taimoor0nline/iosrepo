using Robotics.Api.Identity;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Email;

public static class EmailEndpoints
{
    public static void MapEmail(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/email").RequireAuthorization(Permissions.IdentityManage);
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/settings", (IEmailAdministration service) => service.Settings);
        group.MapGet("/recipients/{id:guid}", (Guid id, HttpContext ctx, IEmailAdministration service, CancellationToken ct) =>
            service.GetRecipientAsync(VerifiedSession(ctx), id, ct));
        group.MapPut("/recipients/{id:guid}", async (Guid id, SetRecipient request, HttpContext ctx, IEmailAdministration service, CancellationToken ct) =>
        {
            await service.SetRecipientAsync(VerifiedSession(ctx), id, request, ct);
            return Results.NoContent();
        });
        group.MapPost("/test", async (HttpContext ctx, IEmailAdministration service, CancellationToken ct) =>
            Results.Accepted(value: await service.QueueTestAsync(VerifiedSession(ctx), ct))).RequireRateLimiting("login");
        group.MapPost("/recovery/{id:guid}", async (Guid id, HttpContext ctx, IEmailRecovery service, CancellationToken ct) =>
            Results.Accepted(value: await service.QueueRecoveryAsync(VerifiedSession(ctx), id, ct))).RequireRateLimiting("login");
        group.MapGet("/deliveries", (HttpContext ctx, IEmailAdministration service, CancellationToken ct) =>
        {
            var filters = ProtectedRegistryEndpoints.RequestFrom(ctx.Request.Query);
            return service.ListAsync(VerifiedSession(ctx), new DirectoryFilters(filters.ParseCommon(),
                ctx.Request.Query.ContainsKey("sortBy") ? filters.SortBy : null, filters.Status), ct);
        });
        group.MapGet("/deliveries/{id:guid}", async (Guid id, HttpContext ctx, IEmailAdministration service, CancellationToken ct) =>
            await service.FindAsync(VerifiedSession(ctx), id, ct) is { } found ? Results.Ok(found) : Results.NotFound());
    }
}
