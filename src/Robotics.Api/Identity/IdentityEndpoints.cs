using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Api.Identity;

public static class IdentityEndpoints
{
    public static void MapLocalIdentity(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/identity");
        group.AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapAdministration();
        group.MapDirectoryQueries();
        group.MapServiceAccounts();
        group.MapSessionManagement();
        group.MapPasswordEndpoints();
        group.MapWorkspaceAccess();
        group.MapPost("/login", async (LoginRequest request, ILocalIdentity service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var session = await service.SignInAsync(request.Username, request.Password, ct);
            return session is null ? Results.Unauthorized() : Results.Ok(session);
        }).AllowAnonymous().RequireRateLimiting("login");

        group.MapPost("/federated-exchange",async (FederatedExchangeRequest request,IFederatedIdentity federation,CancellationToken ct)=>
        {
            var session=await federation.ExchangeAsync(request.AccessToken,ct);
            return session is null?Results.Unauthorized():Results.Ok(session);
        }).AllowAnonymous().RequireRateLimiting("federated-exchange");

        group.MapGet("/me", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var session = SessionAuthenticationHandler.VerifiedSession(context);
            return Results.Ok(new { session.ActorId, session.DisplayName, session.Scope.OrganizationId,
                session.Scope.WorkspaceId, session.IsService, session.IsPartner, session.Permissions });
        }).RequireAuthorization();

        group.MapPost("/logout", async (HttpContext context, ILocalIdentity service, CancellationToken ct) =>
        {
            await service.RevokeAsync(SessionAuthenticationHandler.VerifiedSession(context), ct);
            return Results.NoContent();
        }).RequireAuthorization();
    }

    public static async Task BootstrapLocalIdentityAsync(this WebApplication app)
    {
        static string Required(string key) => Environment.GetEnvironmentVariable(key)
            ?? throw new InvalidOperationException($"Set {key} before bootstrapping identity.");
        var scope = new RecordScope(Guid.Parse(Required("AXONFORGE_BOOTSTRAP_ORG")),
            Guid.Parse(Required("AXONFORGE_BOOTSTRAP_WORKSPACE")));
        await using var services = app.Services.CreateAsyncScope();
        var bootstrap = services.ServiceProvider.GetRequiredService<IIdentityBootstrap>();
        await bootstrap.BootstrapAsync(scope, Required("AXONFORGE_BOOTSTRAP_USERNAME"),
            Required("AXONFORGE_BOOTSTRAP_DISPLAY_NAME"), Required("AXONFORGE_BOOTSTRAP_PASSWORD"));
    }

    public sealed record LoginRequest(string? Username, string? Password)
    {
        public override string ToString() => nameof(LoginRequest);
    }
}
