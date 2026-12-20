using Robotics.Application.Identity;
using Robotics.Application.Lists;

namespace Robotics.Api.Identity;

public static class SessionEndpoints
{
    public static void MapSessionManagement(this RouteGroupBuilder group)
    {
        group.MapGet("/sessions", async (HttpContext context, ISessionManagement service, CancellationToken ct) =>
        {
            var caller = SessionAuthenticationHandler.VerifiedSession(context);
            var values = context.Request.Query;
            foreach (var key in values.Keys)
                if (key is not ("userId" or "page" or "pageSize" or "sortBy" or "sortDirection"))
                    throw new ArgumentException("Unsupported query parameter.", "query");

            Guid? userId = null;
            if (values.TryGetValue("userId", out var ids))
                userId = ids.Count == 1 && Guid.TryParse(ids[0], out var id) ? id :
                    throw new ArgumentException("Invalid user identifier.", "userId");

            var request = ProtectedRegistryEndpoints.RequestFrom(values);
            var common = request.ParseCommon();
            var query = values.ContainsKey("sortDirection") ? common : new ListQuery(common.Page, common.PageSize, descending: true);
            var sort = values.ContainsKey("sortBy") ? request.SortBy switch
            {
                "issuedAt" => SessionSort.IssuedAt,
                "expiresAt" => SessionSort.ExpiresAt,
                _ => throw new ArgumentException("Unsupported session sort.", "sortBy")
            } : SessionSort.IssuedAt;
            return Results.Ok(await service.ListAsync(caller, userId, query, sort, ct));
        }).RequireAuthorization();

        group.MapDelete("/sessions/{id:guid}", async (Guid id, HttpContext context, ISessionManagement service, CancellationToken ct) =>
        {
            await service.RevokeAsync(SessionAuthenticationHandler.VerifiedSession(context), id, ct);
            return Results.NoContent();
        }).RequireAuthorization();

        group.MapDelete("/users/{id:guid}/sessions", async (Guid id, HttpContext context, ISessionManagement service, CancellationToken ct) =>
        {
            await service.RevokeAllAsync(SessionAuthenticationHandler.VerifiedSession(context), id, ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.IdentityManage);
    }
}
