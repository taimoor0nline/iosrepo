using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Api;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Robotics.Tests;

internal sealed class IdentityHarness : IAsyncDisposable
{
    public const string AdminPassword = "Fixture only: admin password 432";
    private readonly TestDatabase database;
    private readonly WebApplication app;
    public RecordScope Scope { get; }
    public Guid AdminId { get; private set; }
    public Guid AdminRoleId { get; private set; }
    public string ConnectionString => database.ConnectionString;
    public NpgsqlDataSource Source { get; }
    public HttpClient Client { get; } = new();
    public HttpClient Anonymous { get; } = new();

    private IdentityHarness(TestDatabase database, bool development, RecordScope scope, string[] extraArgs)
    {
        this.database = database;
        Scope = scope;
        Source = NpgsqlDataSource.Create(ConnectionString);
        app = RoboticsWebApp.Build(["--ConnectionStrings:Registry=" + ConnectionString,
            development ? "--environment=Development" : "--environment=Production", "--urls=http://127.0.0.1:0", "--Logging:LogLevel:Default=Warning", ..extraArgs]);
    }

    public static Task<IdentityHarness> CreateAsync(bool development = false, params string[] extraArgs) =>
        CreateScopedAsync(new RecordScope(Guid.NewGuid(),Guid.NewGuid()),development,extraArgs);

    public static async Task<IdentityHarness> CreateScopedAsync(RecordScope scope, bool development, params string[] extraArgs)
    {
        var h = new IdentityHarness(await TestDatabase.CreateAsync(), development,scope,extraArgs);
        try
        {
            await using var db = h.database.Open();
            await db.Database.MigrateAsync();
            var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
            await identity.BootstrapAsync(h.Scope, "admin", "Test Administrator", AdminPassword);
            h.AdminId = await db.Actors.Select(a => a.Id).SingleAsync();
            await using var role = h.Source.CreateCommand("SELECT role_id FROM identity_accounts");
            h.AdminRoleId = (Guid)(await role.ExecuteScalarAsync())!;
            await h.app.StartAsync();
            h.Client.BaseAddress = h.Anonymous.BaseAddress = new Uri(h.app.Urls.Single());
            using var login = await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
                new { username = "admin", password = AdminPassword });
            var session = await login.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>();
            h.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
            return h;
        }
        catch
        {
            await h.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        Anonymous.Dispose();
        await app.DisposeAsync();
        await Source.DisposeAsync();
        await database.DisposeAsync();
    }
}
