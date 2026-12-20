using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Infrastructure.Persistence;

namespace Robotics.Tests;

internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly string admin;
    private readonly string name;
    public string ConnectionString { get; }

    private TestDatabase(string admin, string name)
    {
        this.admin = admin;
        this.name = name;
        ConnectionString = new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false }.ConnectionString;
    }

    public static async Task<TestDatabase> CreateAsync()
    {
        var configured = Environment.GetEnvironmentVariable("AXONFORGE_TEST_POSTGRES")
            ?? throw new InvalidOperationException("AXONFORGE_TEST_POSTGRES must point to a disposable PostgreSQL test server with CREATE DATABASE permission.");
        var admin = new NpgsqlConnectionStringBuilder(configured) { Pooling = false }.ConnectionString;
        var name = "axonforge_r02_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await command.ExecuteNonQueryAsync();
        return new TestDatabase(admin, name);
    }

    public RegistryDbContext Open() => new(new DbContextOptionsBuilder<RegistryDbContext>()
        .UseNpgsql(ConnectionString).Options);

    public async ValueTask DisposeAsync()
    {
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE \"{name}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }
}
