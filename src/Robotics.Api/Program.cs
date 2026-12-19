using Microsoft.EntityFrameworkCore;
using Robotics.Api;
using Robotics.Application.Lists;
using Robotics.Application.Persistence;
using Robotics.Infrastructure.Persistence;

var migrate = args.Contains("--migrate", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(x => x != "--migrate").ToArray());
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
var registryConnection = builder.Configuration.GetConnectionString("Registry");
if (!string.IsNullOrWhiteSpace(registryConnection))
{
    builder.Services.AddDbContext<RegistryDbContext>(options => options.UseNpgsql(registryConnection));
    builder.Services.AddScoped<IRegistryStore, RegistryStore>();
    builder.Services.AddScoped<IAssetListReader, AssetListReader>();
}
if (migrate && string.IsNullOrWhiteSpace(registryConnection))
    throw new InvalidOperationException("Set ConnectionStrings__Registry before running migrations.");
builder.Services.AddHttpClient<EngineClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ROBOTICS_ENGINE_URL"] ?? "http://127.0.0.1:5081");
    client.Timeout = TimeSpan.FromSeconds(3);
});
var app = builder.Build();
if (migrate)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<RegistryDbContext>().Database.MigrateAsync();
    return;
}
app.UseExceptionHandler();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
// Registry HTTP routes remain unmapped until verified identity and authorization are implemented in R03.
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
});
app.Run();
