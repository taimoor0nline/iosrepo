using Robotics.Api.Contracts;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Application.Persistence;
using Robotics.Domain.Assets;

namespace Robotics.Api.Identity;

public static class ProtectedRegistryEndpoints
{
    public static void MapProtectedRegistry(this WebApplication app)
    {
        var assets = app.MapGroup("/api/v1/assets").RequireAuthorization(Permissions.RegistryRead);
        assets.MapGet("/", async (IAssetListReader reader,
            HttpContext context, CancellationToken ct) =>
        {
            try
            {
                var filters = RequestFrom(context.Request.Query).Parse();
                var scope = SessionAuthenticationHandler.VerifiedSession(context).Scope;
                var result = await reader.ReadAsync(scope, filters.Query, filters.SortBy, filters.Status, ct);
                return Results.Ok(AssetListResponse.From(result));
            }
            catch (ArgumentException e)
            {
                var problem = RegistryProblems.From(e);
                return Results.Problem(problem);
            }
        });

        assets.MapGet("/{id:guid}", async (Guid id, IRegistryStore store, HttpContext context, CancellationToken ct) =>
        {
            var scope = SessionAuthenticationHandler.VerifiedSession(context).Scope;
            var result = await store.FindAsync<AssetRecord>(scope, id, ct);
            return result is null ? Results.NotFound() : Results.Ok(AssetListItem.From(result));
        });
    }

    internal static AssetListRequest RequestFrom(IQueryCollection query)
    {
        string? Value(string key) => !query.TryGetValue(key, out var values) ? null :
            values.Count == 1 ? values[0] : throw new ArgumentException("Duplicate query value.", key);
        int Int(string key, int fallback) => Value(key) is not { } value ? fallback :
            int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var result)
                ? result : throw new ArgumentException("Invalid integer.", key);
        Guid? Id(string key) => Value(key) is not { } value ? null :
            Guid.TryParse(value, out var result) ? result : throw new ArgumentException("Invalid identifier.", key);

        return new AssetListRequest
        {
            Page = Int("page", 1), PageSize = Int("pageSize", 25), Search = Value("search"),
            SortBy = Value("sortBy") ?? "code", SortDirection = Value("sortDirection") ?? "asc",
            Status = Value("status"), CreatedBy = Id("createdBy"), UpdatedBy = Id("updatedBy"),
            CreatedFrom = Value("createdFrom"), CreatedToExclusive = Value("createdToExclusive"),
            UpdatedFrom = Value("updatedFrom"), UpdatedToExclusive = Value("updatedToExclusive")
        };
    }
}
