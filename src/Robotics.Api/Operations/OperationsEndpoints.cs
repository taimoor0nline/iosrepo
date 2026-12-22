using System.Text.Json;
using Robotics.Api.Identity;
using Robotics.Application.Identity;
using Robotics.Application.Operations;
using Robotics.Infrastructure.Operations;
using static Robotics.Api.Identity.SessionAuthenticationHandler;

namespace Robotics.Api.Operations;

public static class OperationsEndpoints
{
    public static void AddOperations(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection("AuditExport").Get<AuditExportSettings>() ?? new();
        settings.Validate();
        services.AddSingleton(settings);
        services.AddScoped<IAuditExport, PostgresAuditExport>();
        services.AddScoped<IProviderRecovery, PostgresProviderRecovery>();
    }
    public static void MapOperations(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/workspace").RequireAuthorization(Permissions.IdentityManage);
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            var actor = VerifiedSession(context.HttpContext);
            if (actor.IsPartner || actor.IsService) return Results.Forbid();
            try { return await AdministrationEndpoints.HandleErrors(context, next); }
            catch (AuditExportUnavailableException)
            { return Results.Problem(statusCode: 503, title: "Audit export signing is unavailable."); }
            catch (AuditExportLimitException)
            { return Results.Problem(statusCode: 409, title: "Audit export limit exceeded. Choose a shorter date range."); }
        });
        group.MapPost("/audit-export", async (HttpContext ctx, IAuditExport service, CancellationToken ct) =>
        {
            var request = await ReadExportRequestAsync(ctx.Request, ct);
            return request is null ? Results.Problem(statusCode: 400, title: "Provide exactly from and to UTC dates.")
                : Results.Ok(await service.ExportAsync(VerifiedSession(ctx), request, ct));
        }).Accepts<AuditExportRequest>("application/json");
        group.MapGet("/provider-recovery", async (HttpContext ctx, IProviderRecovery service, CancellationToken ct) =>
            Results.Ok(await service.ReadAsync(VerifiedSession(ctx), ct)));
    }

    private static async Task<AuditExportRequest?> ReadExportRequestAsync(HttpRequest request, CancellationToken ct)
    {
        // Reject oversized/unknown/duplicate fields in every hosting environment
        // rather than letting minimal-API binding exceptions leak into a 500.
        const int limit = 1024;
        if (!request.HasJsonContentType() || request.ContentLength > limit) return null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var bytes = new byte[limit + 1];
        var length = 0;
        try
        {
            while (length < bytes.Length)
            {
                var read = await request.Body.ReadAsync(bytes.AsMemory(length), deadline.Token);
                if (read == 0) break;
                length += read;
            }
            if (length > limit) return null;
            return JsonSerializer.Deserialize<AuditExportRequest>(bytes.AsSpan(0, length),
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { AllowDuplicateProperties = false, MaxDepth = 2 });
        }
        catch (JsonException) { return null; }
        catch (BadHttpRequestException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }
}
