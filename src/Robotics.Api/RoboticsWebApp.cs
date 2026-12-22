using Robotics.Api.Edge;
using Robotics.Api.Integrations;
using Robotics.Application.Assets;
using Robotics.Infrastructure.Assets;
using Robotics.Application.Edge;
using Robotics.Infrastructure.Edge;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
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
    public static WebApplication Build(string[] args, bool migrating = false)
    {
        var builder = WebApplication.CreateBuilder(args);
        IntegrationConfiguration.Load(builder.Configuration);
        if(Environment.GetEnvironmentVariable("AXONFORGE_REGISTRY_CONNECTION_FILE") is {Length:>0} connectionFile){
            if(!Path.IsPathFullyQualified(connectionFile)||!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Registry")))
                throw new InvalidOperationException("Configure either the registry connection file or the direct connection string, not both.");
            using var stream=File.OpenRead(connectionFile);
            if(stream.Length is <1 or >4096)throw new InvalidOperationException("Invalid registry connection file size.");
            using var reader=new StreamReader(stream);builder.Configuration["ConnectionStrings:Registry"]=reader.ReadToEnd().Trim();
        }
        var trustedProxy=Environment.GetEnvironmentVariable("AXONFORGE_TRUSTED_PROXY_IP");
        if(!string.IsNullOrWhiteSpace(trustedProxy)){
            if(!IPAddress.TryParse(trustedProxy,out var ip))throw new InvalidOperationException("Trusted proxy must be one exact IP address.");
            builder.Services.Configure<ForwardedHeadersOptions>(o=>{
                o.ForwardedHeaders=ForwardedHeaders.XForwardedFor|ForwardedHeaders.XForwardedProto;
                o.ForwardLimit=1;o.KnownIPNetworks.Clear();o.KnownProxies.Clear();o.KnownProxies.Add(ip);
            });
        }
        builder.Services.AddHsts(o=>o.MaxAge=TimeSpan.FromDays(365));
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
        builder.Services.AddSingleton(ActorRateLimits.Load(builder.Configuration));
        builder.Services.AddSingleton<ActorRequestLimiter>();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (rejected, _) => ActorRequestLimiter.RejectAsync(rejected.HttpContext, rejected.Lease);
            options.AddPolicy("edge", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit=120, Window=TimeSpan.FromMinutes(1), QueueLimit=0 }));
            // Anonymous entry points have separate budgets; recovery requests cannot exhaust the login bucket.
            foreach(var lane in new[]{"public-recovery","invitation-accept","federated-exchange","commercial-sync"})
                options.AddPolicy(lane,context=>RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString()??"unknown",
                    _=>new FixedWindowRateLimiterOptions{PermitLimit=20,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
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
        var kerberos = builder.Configuration["AXONFORGE_REGISTRY_AUTH"]?.Trim().ToLowerInvariant() switch
        {
            null or "" or "default" => null,
            "kerberos" => KerberosRegistry.Configure(registryConnection, migrating),
            _ => throw new InvalidOperationException("Use default or kerberos for AXONFORGE_REGISTRY_AUTH.")
        };
        if (!string.IsNullOrWhiteSpace(registryConnection))
        {
            builder.Services.AddSingleton(_ => kerberos?.Build() ?? NpgsqlDataSource.Create(registryConnection));
            builder.Services.AddDbContext<RegistryDbContext>((services, options) =>
                options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>()));
            builder.Services.AddScoped<IRegistryStore, RegistryStore>();
            builder.Services.AddScoped<IAssetListReader, AssetListReader>();
            builder.Services.AddScoped<IAssetManagement, PostgresAssetManagement>();
            builder.Services.AddScoped<IEquipmentProfiles, PostgresEquipmentProfiles>();
            builder.Services.AddScoped<IOemRegistry, PostgresOemRegistry>();
            builder.Services.AddScoped<IEngineeringRecords, PostgresEngineeringRecords>();
            builder.Services.AddScoped<IPilotWorkflow, PostgresPilotWorkflow>();
            builder.Services.AddScoped<IAssetHandoff,PostgresAssetHandoff>();
            builder.Services.AddScoped<ICaptureUsage,PostgresCaptureUsage>();
            builder.Services.AddScoped<IRobotModels,PostgresRobotModels>();
            builder.Services.AddScoped<IStoredEvidence,PostgresStoredEvidence>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddScoped<PostgresLocalIdentity>();
            builder.Services.AddPlatformAdministration(builder.Configuration);
            builder.Services.AddScoped<IWorkspaceAccess, PostgresWorkspaceAccess>();
            builder.Services.AddScoped<IWorkspaceInvitations, PostgresWorkspaceInvitations>();
            builder.Services.AddScoped<WorkspaceSeats>();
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
            builder.Services.AddScoped<ITelemetryCapacity,PostgresTelemetryCapacity>();
            if(builder.Configuration.GetValue<bool>("Retention:ScheduledPurgeEnabled"))
            {
                builder.Services.AddSingleton<ScheduledRetentionRunner>();
                builder.Services.AddHostedService<RetentionWorker>();
            }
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
            builder.Services.AddScoped<ISelfServiceRecovery, PostgresSelfServiceRecovery>();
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
            var federation=builder.Configuration.GetSection("FederatedIdentity").Get<FederatedIdentitySettings>()??new FederatedIdentitySettings();
            federation.Validate(builder.Environment.IsDevelopment());
            builder.Services.AddSingleton(federation);
            builder.Services.AddHttpClient<IFederatedIdentity,IntrospectedFederatedIdentity>(client=>
            {
                client.Timeout=TimeSpan.FromSeconds(3);
                client.MaxResponseContentBufferSize=32768;
            }).ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler
            {
                AllowAutoRedirect=false,UseCookies=false,MaxResponseHeadersLength=32
            }).RedactLoggedHeaders(["Authorization"]);
            var commercial=builder.Configuration.GetSection("Commercial").Get<CommercialSettings>()??new CommercialSettings();
            var commercialOrigin=commercial.Validate(builder.Environment.IsDevelopment());
            builder.Services.AddSingleton(commercial);
            builder.Services.AddSingleton((builder.Configuration.GetSection("Seats").Get<SeatSettings>()
                ?? new SeatSettings()).Validated(commercial));
            builder.Services.AddScoped<CommercialCapturePolicy>();
            builder.Services.AddHttpClient<ICommercialStatus,CorePlatformCommercialStatus>(client=>
            {
                client.BaseAddress=commercialOrigin;
                client.Timeout=TimeSpan.FromSeconds(3);
                client.MaxResponseContentBufferSize=32768;
            }).ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler
            {
                AllowAutoRedirect=false,UseCookies=false,MaxResponseHeadersLength=32
            }).RedactLoggedHeaders(["X-API-Key","Authorization"]);
            builder.Services.AddHttpClient<CorePlatformProductClient>(client=>
            {
                client.BaseAddress=commercialOrigin;
                client.Timeout=TimeSpan.FromSeconds(3);
                client.MaxResponseContentBufferSize=131072;
            }).ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler
            {
                AllowAutoRedirect=false,UseCookies=false,MaxResponseHeadersLength=32
            }).RedactLoggedHeaders(["X-API-Key","Authorization"]);
            builder.Services.AddScoped<ICommercialDirectory>(sp=>sp.GetRequiredService<CorePlatformProductClient>());
            builder.Services.AddScoped<ICommercialUsageDelivery,PostgresCommercialUsageDelivery>();
            if (commercial.ScheduledUsageDeliveryEnabled)
            {
                builder.Services.AddSingleton<IScheduledUsageCoordinator, PostgresScheduledUsageCoordinator>();
                builder.Services.AddHostedService<ScheduledCommercialUsageWorker>();
            }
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
                }).RedactLoggedHeaders(["X-API-Key","Authorization"]);
        }
        builder.Services.AddHttpClient<EngineClient>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["ROBOTICS_ENGINE_URL"] ?? "http://127.0.0.1:5081");
            client.Timeout = TimeSpan.FromSeconds(3);
        });
        var app = builder.Build();
        if(!string.IsNullOrWhiteSpace(trustedProxy))app.UseForwardedHeaders();
        if(!app.Environment.IsDevelopment())app.UseHsts();
        app.Use(async (context,next)=>{
            context.Response.OnStarting(()=>{
                var headers=context.Response.Headers;
                headers.CacheControl="no-store";
                headers["X-Content-Type-Options"]="nosniff";
                headers["X-Frame-Options"]="DENY";
                headers["Referrer-Policy"]="no-referrer";
                headers["Content-Security-Policy"]="default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
                return Task.CompletedTask;
            });
            await next(context);
        });
        app.UseExceptionHandler();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<ActorRequestLimiter>();
        app.MapGet("/health/live",()=>Results.Ok(new {status="live"})).AllowAnonymous();
        app.MapGet("/health/ready", ReadinessAsync).AllowAnonymous();
        if (app.Environment.IsDevelopment()) app.MapOpenApi().RequireAuthorization();
        if (!string.IsNullOrWhiteSpace(registryConnection))
        {
            app.MapLocalIdentity();
            app.MapPlatformAdministration();
            app.MapInvitationEndpoints();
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

    private static async Task<IResult> ReadinessAsync(HttpContext context, CancellationToken ct)
    {
        var source = context.RequestServices.GetService<NpgsqlDataSource>();
        if (source is null) return Results.StatusCode(503);

        // Check the migrations required by this binary, including during rolling upgrades.
        // Bound connection acquisition as well as the command, and never expose schema details.
        var db = context.RequestServices.GetRequiredService<RegistryDbContext>();
        var required = db.Database.GetMigrations().ToArray();
        if (required.Length == 0) return Results.StatusCode(503);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await using var command = source.CreateCommand("""
                SELECT count(*) = cardinality(@required)
                FROM "__EFMigrationsHistory" WHERE "MigrationId" = ANY(@required)
                """);
            command.CommandTimeout = 3;
            command.Parameters.AddWithValue("required", required);
            if (await command.ExecuteScalarAsync(deadline.Token) is true)
                return Results.Ok(new { status = "ready" });
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException ||
                                  e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Results.StatusCode(503);
        }
        return Results.StatusCode(503);
    }
}
