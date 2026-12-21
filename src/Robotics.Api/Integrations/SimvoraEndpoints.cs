using Robotics.Api.Identity;
using Robotics.Application.Assets;
using Robotics.Domain.Records;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Integrations;

public static class SimvoraEndpoints
{
    public static void MapSimvora(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/integrations/simvora").RequireAuthorization(Permissions.RegistryRead);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var principal = VerifiedSession(ctx.HttpContext);
            if (principal.IsService || principal.IsPartner) return Results.Forbid();
            try { return await next(ctx); }
            catch (SimvoraThrottledException throttled)
            {
                ctx.HttpContext.Response.Headers.RetryAfter = throttled.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Results.Problem(statusCode: 429, title: $"Studio request limit reached. Retry in {throttled.RetryAfterSeconds} seconds.");
            }
            catch (SimvoraResultDeniedException)
            {
                return Results.Problem(statusCode: 403, title: "Studio result access denied. Check the account link and result release.");
            }
            catch (SimvoraLaunchDeniedException)
            {
                return Results.Problem(statusCode: 403, title: "Studio launch denied. Check the account link and simulator access.");
            }
            catch (SimvoraUnavailableException) { return Results.Problem(statusCode: 503, title: "Simulation provider unavailable."); }
            catch (SimvoraProtocolException) { return Results.Problem(statusCode: 502, title: "Invalid simulation provider response."); }
            catch (ArgumentException) { return Results.Problem(statusCode: 400, title: "Invalid catalog query."); }
        });
        group.MapGet("/capabilities", async (HttpContext ctx, ISimvoraCatalog catalog, CancellationToken ct) =>
            Results.Ok(await catalog.CapabilitiesAsync(VerifiedSession(ctx).Scope, ct)));
        group.MapPost("/launches", async (HttpContext ctx, SimvoraLaunchRequest request, ISimvoraCatalog catalog, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var principal = VerifiedSession(ctx);
            return Results.Ok(await catalog.LaunchAsync(principal.Scope, principal.ActorId, request.SimulatorReferenceId, ct));
        }).RequireAuthorization(Permissions.KinematicsUse);
        group.MapPost("/results/import", async (HttpContext ctx, SimvoraResultImport request, ISimvoraCatalog catalog,
            IEngineeringRecords records, CancellationToken ct) =>
        {
            var principal = VerifiedSession(ctx);
            request.Validate();
            var project = await records.FindAsync(principal.Scope, "project", request.ProjectId, ct)
                ?? throw new KeyNotFoundException();
            if (project.Lifecycle == "retired" || project.Version != request.ProjectVersion ||
                project.ProfileRevision != request.ProfileRevision) throw new RecordVersionConflictException();
            var manifest = await catalog.ResultAsync(principal.Scope, principal.ActorId, request, ct);
            // Persistence rechecks project and profile versions under the workspace lock.
            try
            {
                var saved = await records.ImportSimvoraResultAsync(principal, manifest, ct);
                return Results.Created($"/api/v1/engineering/validation/{saved.Id}", saved);
            }
            catch (KeyNotFoundException) { throw new RecordVersionConflictException(); }
        }).RequireAuthorization(Permissions.KinematicsUse, Permissions.IdentityManage)
          .AddEndpointFilter(AdministrationEndpoints.HandleErrors);
        group.MapGet("/catalog", async (HttpContext ctx, ISimvoraCatalog catalog, CancellationToken ct) =>
            Results.Ok(await catalog.ReadAsync(VerifiedSession(ctx).Scope, Parse(ctx.Request.Query), ct)));
    }

    private static SimvoraQuery Parse(IQueryCollection q)
    {
        if (q.Any(k => k.Value.Count != 1 || k.Key is not ("page" or "pageSize" or "sortBy" or "sortDirection" or "search")))
            throw new ArgumentException();
        var page = ParseInt(q, "page", 1);
        var size = ParseInt(q, "pageSize", 25);
        var search = q["search"].ToString().Trim();
        if (page is < 1 or > 10000 || size is not (10 or 25 or 50) || search.Length > 100 || search.Any(char.IsControl) ||
            (q.ContainsKey("sortBy") && q["sortBy"] != "title") || (q.ContainsKey("sortDirection") && q["sortDirection"] != "asc"))
            throw new ArgumentException();
        return new(page, size, search);
    }
    private static int ParseInt(IQueryCollection q, string name, int fallback) =>
        !q.ContainsKey(name) ? fallback : int.TryParse(q[name], out var value) ? value : throw new ArgumentException();
}
