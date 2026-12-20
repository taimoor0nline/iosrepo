using Robotics.Application.Identity;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Identity;

public static class ServiceAccountEndpoints
{
    public static void MapServiceAccounts(this RouteGroupBuilder group)
    {
        var services = group.MapGroup("/services").RequireAuthorization(Permissions.IdentityManage);

        services.MapPost("", async (CreateServiceAccount request, IServiceAccounts accounts, HttpContext context,
            CancellationToken ct) =>
        {
            var issued = await accounts.CreateAsync(VerifiedSession(context), request, ct);
            return Results.Created($"/api/v1/identity/services/{issued.Id}", issued);
        });

        services.MapPost("/{id:guid}/rotate", async (Guid id, RotateServiceCredential request,
            IServiceAccounts accounts, HttpContext context, CancellationToken ct) =>
            Results.Ok(await accounts.RotateAsync(VerifiedSession(context), id, request.Version, ct)));

        services.MapDelete("/{id:guid}", async (Guid id, Guid version, IServiceAccounts accounts,
            HttpContext context, CancellationToken ct) =>
        {
            await accounts.DisableAsync(VerifiedSession(context), id, version, ct);
            return Results.NoContent();
        });
    }
}
