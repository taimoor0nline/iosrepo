using Robotics.Api;
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient<EngineClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ROBOTICS_ENGINE_URL"] ?? "http://127.0.0.1:5081");
    client.Timeout = TimeSpan.FromSeconds(3);
});
var app = builder.Build();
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
