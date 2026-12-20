using Robotics.Api.Edge;
using Robotics.Api.Integrations;
using Robotics.Application.Assets;
using Robotics.Infrastructure.Assets;
using Robotics.Application.Edge;
using Robotics.Infrastructure.Edge;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using System.Threading.RateLimiting;
using Npgsql;
using Robotics.Api.Email;
using Robotics.Api.Workspaces;
using Robotics.Application.Workspaces;
using Robotics.Application.Integrations;
using Robotics.Infrastructure.Integrations;
using Robotics.Infrastructure.Workspaces;
using Robotics.Application.Email;
using Robotics.Infrastructure.Email;
using Robotics.Api.Identity;
using Robotics.Application.Identity;
using Robotics.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Robotics.Application.Lists;
using Robotics.Application.Persistence;
using Robotics.Infrastructure.Persistence;

namespace Robotics.Api;

public static class RoboticsWebApp
{
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddProblemDetails();
        builder.Services.AddOpenApi();
        builder.Services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, _ => {});
        builder.Services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            foreach (var permission in Permissions.All)
                options.AddPolicy(permission, policy => policy.RequireAuthenticatedUser()
                    .RequireClaim(SessionAuthenticationHandler.PermissionClaim, permission));
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("edge", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit=120, Window=TimeSpan.FromMinutes(1), QueueLimit=0 }));
            options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
        });
        var registryConnection = builder.Configuration.GetConnectionString("Registry");
        if (!string.IsNullOrWhiteSpace(registryConnection))
        {
            builder.Services.AddDbContext<RegistryDbContext>(options => options.UseNpgsql(registryConnection));
            builder.Services.AddScoped<IRegistryStore, RegistryStore>();
            builder.Services.AddScoped<IAssetListReader, AssetListReader>();
            builder.Services.AddScoped<IAssetManagement, PostgresAssetManagement>();
            builder.Services.AddScoped<IEquipmentProfiles, PostgresEquipmentProfiles>();
            builder.Services.AddScoped<IEngineeringRecords, PostgresEngineeringRecords>();
            builder.Services.AddScoped<IAssetHandoff,PostgresAssetHandoff>();
            builder.Services.AddScoped<IRobotModels,PostgresRobotModels>();
            builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(registryConnection));
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddScoped<PostgresLocalIdentity>();
            builder.Services.AddScoped<IDirectoryQueries, PostgresDirectoryQueries>();
            builder.Services.AddScoped<IUserAdministration, PostgresUserAdministration>();
            builder.Services.AddScoped<IRoleAdministration, PostgresRoleAdministration>();
            builder.Services.AddScoped<ISessionManagement, PostgresSessionManagement>();
            builder.Services.AddScoped<IServiceAccounts, PostgresServiceAccounts>();
            var edge = builder.Configuration.GetSection("Edge").Get<EdgeSettings>() ?? new EdgeSettings();
            builder.Services.AddSingleton(edge);
            builder.Services.AddSingleton(new EdgeConfigurationSigner(edge, TimeProvider.System));
            builder.Services.AddScoped<IEdgeRegistry, PostgresEdgeRegistry>();
            builder.Services.AddScoped<IChannelRegistry, PostgresChannelRegistry>();
            builder.Services.AddScoped<IObservationStore, PostgresObservationStore>();
            builder.Services.AddScoped<IFleetOverview,PostgresFleetOverview>();
            builder.Services.AddScoped<ITelemetryRetention,PostgresTelemetryRetention>();
            builder.Services.AddScoped<IAdvisoryMonitoring,PostgresAdvisoryMonitoring>();
            var smtp = builder.Configuration.GetSection("Email").Get<SmtpSettings>() ?? new SmtpSettings();
            smtp.Validate();
            builder.Services.AddSingleton(smtp);
            builder.Services.AddSingleton<EmailPayloadProtection>();
            builder.Services.AddSingleton<EmailOutboxWriter>();
            builder.Services.AddSingleton<IEmailTransport, SmtpTransport>();
            builder.Services.AddSingleton<EmailDispatcher>();
            if (smtp.Enabled) builder.Services.AddHostedService<EmailWorker>();
            builder.Services.AddScoped<IEmailAdministration, PostgresEmailAdministration>();
            builder.Services.AddScoped<IEmailRecovery, PostgresPasswordRecovery>();
            builder.Services.AddScoped<IPasswordRecovery, PostgresPasswordRecovery>();
            builder.Services.AddScoped<IOfflinePasswordRecovery, PostgresPasswordRecovery>();
            builder.Services.AddScoped<ILocalIdentity>(sp => sp.GetRequiredService<PostgresLocalIdentity>());
            builder.Services.AddScoped<IIdentityBootstrap>(sp => sp.GetRequiredService<PostgresLocalIdentity>());
            builder.Services.AddScoped<IWorkspaceProvisioning>(sp => sp.GetRequiredService<PostgresLocalIdentity>());
            builder.Services.AddScoped<IWorkspaceCatalog, PostgresWorkspaceCatalog>();
            var simvora = builder.Configuration.GetSection("Simvora").Get<SimvoraSettings>() ?? new();
            var simvoraOrigin = simvora.Validate(builder.Environment.IsDevelopment());
            builder.Services.AddSingleton(simvora);
            builder.Services.AddHttpClient<ISimvoraCatalog, SimvoraCatalog>(client =>
            {
                client.BaseAddress = simvoraOrigin;
                client.Timeout = TimeSpan.FromSeconds(4);
                client.MaxResponseContentBufferSize = 262144;
            }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseCookies = false, MaxResponseHeadersLength = 32
            }).RedactLoggedHeaders(["Authorization"]);
            var core=builder.Configuration.GetSection("CorePlatform").Get<CorePlatformSettings>()??new CorePlatformSettings();
            var coreOrigin=core.Validate(builder.Environment.IsDevelopment());
            builder.Services.AddSingleton(core);
            if(coreOrigin is not null)
                builder.Services.AddHttpClient<ICorePlatformIdentity,CorePlatformIdentity>(client=>
                {
                    client.BaseAddress=coreOrigin;
                    client.Timeout=TimeSpan.FromSeconds(3);
                    client.MaxResponseContentBufferSize=65536;
                }).ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler
                {
                    AllowAutoRedirect=false,UseCookies=false,MaxResponseHeadersLength=32
                }).RedactLoggedHeaders(["X-API-Key"]);
        }
        builder.Services.AddHttpClient<EngineClient>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["ROBOTICS_ENGINE_URL"] ?? "http://127.0.0.1:5081");
            client.Timeout = TimeSpan.FromSeconds(3);
        });
        var app = builder.Build();
        app.UseExceptionHandler();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            await next(context);
        });
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        if (app.Environment.IsDevelopment()) app.MapOpenApi().RequireAuthorization();
        if (!string.IsNullOrWhiteSpace(registryConnection))
        {
            app.MapLocalIdentity();
            app.MapEmail();
            app.MapProtectedRegistry();
            app.MapAssetManagement();
            app.MapEquipmentProfiles();
            app.MapEngineering();
            app.MapRobotModels();
            app.MapWorkspaceAdministration();
            app.MapEdge();
            app.MapChannels();
            app.MapObservationHistory();
            app.MapFleetOverview();
            app.MapRetention();
            app.MapAdvisoryMonitoring();
            app.MapSimvora();
            app.MapAssetHandoff();
        }
        app.MapPost("/kinematics/forward", async (ArmRequest arm, EngineClient engine, CancellationToken ct) =>
        {
            if (!arm.IsValid()) return Results.BadRequest("Lengths must be positive and all inputs finite.");
            try
            {
                using var response = await engine.ForwardAsync(arm, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
                    return Results.BadRequest("Invalid kinematics input.");
                if (!response.IsSuccessStatusCode) return Results.StatusCode(502);
                var position = await response.Content.ReadFromJsonAsync<Position>(cancellationToken: ct);
                return position is null ? Results.StatusCode(502) : Results.Ok(position);
            }
            catch (HttpRequestException) { return Results.StatusCode(503); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Results.StatusCode(504); }
            catch (System.Text.Json.JsonException) { return Results.StatusCode(502); }
        }).RequireAuthorization(Permissions.KinematicsUse);
        return app;
    }
}
