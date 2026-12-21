using Robotics.Application.Identity;
using Robotics.Domain.Registry;

namespace Robotics.Api.Identity;

public static class DirectoryEndpoints
{
    public static void MapDirectoryQueries(this RouteGroupBuilder group)
    {
        var directory = group.MapGroup("").RequireAuthorization(Permissions.IdentityManage);
        group.MapGet("/actors", async (IDirectoryQueries queries, HttpContext context, CancellationToken ct) =>
        {
            var principal = SessionAuthenticationHandler.VerifiedSession(context);
            if (principal.IsService || principal.IsPartner || !(principal.HasPermission(Permissions.IdentityManage) || principal.HasPermission(Permissions.RegistryRead)))
                return Results.Forbid();
            return Results.Ok(await queries.ActorsAsync(principal.Scope, Filters(context).Query, ct));
        });
        group.MapGet("/actor-names", async (IDirectoryQueries queries, HttpContext context, CancellationToken ct) =>
        {
            var principal = SessionAuthenticationHandler.VerifiedSession(context);
            if (principal.IsService || principal.IsPartner || !(principal.HasPermission(Permissions.IdentityManage) || principal.HasPermission(Permissions.RegistryRead)))
                return Results.Forbid();
            var ids = context.Request.Query["id"];
            if (ids.Count is < 1 or > 200 || ids.Any(x => !Guid.TryParse(x,out _)))
                throw new ArgumentException("Specify 1–200 actor IDs.");
            var selected = ids.Select(x => Guid.Parse(x!)).ToArray();
            var scope = principal.Scope;
            var items = await queries.ActorNamesAsync(scope, selected, ct);
            return Results.Ok(items);
        });
        directory.MapGet("/permissions", () => Results.Ok(Permissions.All));
        MapAccounts(directory, "/users", ActorKind.User);
        MapAccounts(directory, "/services", ActorKind.Service);

        directory.MapGet("/roles", async (IDirectoryQueries queries, HttpContext context, CancellationToken ct) =>
        {
            var scope = SessionAuthenticationHandler.VerifiedSession(context).Scope;
            return Results.Ok(await queries.RolesAsync(scope, Filters(context), ct));
        });
        directory.MapGet("/roles/{id:guid}", async (Guid id, IDirectoryQueries queries, HttpContext context, CancellationToken ct) =>
        {
            var scope = SessionAuthenticationHandler.VerifiedSession(context).Scope;
            var role = await queries.RoleAsync(scope, id, ct);
            return role is null ? Results.NotFound() : Results.Ok(role);
        });
    }

    private static void MapAccounts(RouteGroupBuilder directory, string path, ActorKind kind)
    {
        var accounts = directory.MapGroup(path);
        accounts.MapGet("/", async (IDirectoryQueries queries, HttpContext context, CancellationToken ct) =>
        {
            var scope = SessionAuthenticationHandler.VerifiedSession(context).Scope;
            return Results.Ok(await queries.AccountsAsync(scope, kind, Filters(context), ct));
        });
        accounts.MapGet("/{id:guid}", async (Guid id, IDirectoryQueries queries, HttpContext context, CancellationToken ct) =>
        {
            var scope = SessionAuthenticationHandler.VerifiedSession(context).Scope;
            var account = await queries.AccountAsync(scope, kind, id, ct);
            return account is null ? Results.NotFound() : Results.Ok(account);
        });
    }

    internal static DirectoryFilters Filters(HttpContext context)
    {
        var query = context.Request.Query;
        var request = ProtectedRegistryEndpoints.RequestFrom(query);
        return new DirectoryFilters(request.ParseCommon(), query.ContainsKey("sortBy") ? request.SortBy : null, request.Status);
    }
}
