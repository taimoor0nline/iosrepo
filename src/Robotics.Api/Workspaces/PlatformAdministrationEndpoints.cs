using Robotics.Api.Identity;
using Robotics.Application.Identity;
using Robotics.Application.Workspaces;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Workspaces;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Workspaces;

public static class PlatformAdministrationEndpoints
{
    public static void AddPlatformAdministration(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection("PlatformAdministration").Get<PlatformAdministrationSettings>() ?? new();
        settings.Validate();
        services.AddSingleton(settings);
        services.AddScoped<PlatformProvisioningPolicy>();
        services.AddScoped<IPlatformAdministration, PostgresPlatformAdministration>();
    }

    public static void MapPlatformAdministration(this WebApplication app)
    {
        var platform = app.MapGroup("/api/v1/platform").RequireAuthorization();
        platform.AddEndpointFilter((context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return AdministrationEndpoints.HandleErrors(context, next);
        });
        platform.MapGet("/access", async (HttpContext context, IPlatformAdministration service,
            PlatformProvisioningPolicy policy, CancellationToken ct) =>
        {
            var canManage = await service.CanManageAsync(VerifiedSession(context), ct);
            return Results.Ok(new { canManage, commercial = canManage && policy.Integrated });
        });
        var management = platform.MapGroup("").RequireAuthorization(Permissions.IdentityManage);
        management.MapGet("/workspaces", async (HttpContext context, Guid? organizationId, IPlatformAdministration service,
            CancellationToken ct) =>
        {
            var query = context.Request.Query;
            var request = ProtectedRegistryEndpoints.RequestFrom(query);
            var filters = new DirectoryFilters(request.ParseCommon(), query.ContainsKey("sortBy") ? request.SortBy : null, request.Status);
            return Results.Ok(await service.ListAsync(VerifiedSession(context), filters, organizationId, ct));
        });
        management.MapPost("/organizations/{organizationId:guid}/catalog-export", async (HttpContext context,
            Guid organizationId, IPlatformAdministration service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.ExportAsync(VerifiedSession(context), organizationId, ct)); }
            catch (CatalogExportLimitException) { return Results.Problem(statusCode:409,title:"Catalog export exceeds the 500-workspace limit."); }
        });
        management.MapPost("/organizations", (HttpContext context, CreateOrganization request,
            IPlatformAdministration service, CancellationToken ct) =>
            CreatedAsync(service.CreateAsync(VerifiedSession(context), request, ct)));
        management.MapPost("/organizations/{organizationId:guid}/workspaces", (HttpContext context, Guid organizationId,
            CreateWorkspace request, IPlatformAdministration service, CancellationToken ct) =>
            CreatedAsync(service.AddAsync(VerifiedSession(context), organizationId, request, ct)));
        management.MapPut("/organizations/{organizationId:guid}", async (HttpContext context, Guid organizationId,
            RenameOrganization request, IPlatformAdministration service, CancellationToken ct) =>
            Results.Ok(await service.RenameAsync(VerifiedSession(context), organizationId, request, ct)));
    }

    private static async Task<IResult> CreatedAsync(Task<RecordScope> provision)
    {
        try
        {
            var scope = await provision;
            return Results.Created($"/api/v1/platform/workspaces?organizationId={scope.OrganizationId}", scope);
        }
        catch (CommercialProvisioningException)
        {
            return Results.Problem(statusCode: 503, title: "Cannot verify the mapped directory and entitlement.");
        }
    }
}
