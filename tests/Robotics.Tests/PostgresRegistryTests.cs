using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Robotics.Application.Lists;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;
using Robotics.Infrastructure.Persistence;
using Xunit;

namespace Robotics.Tests;

public sealed class PostgresRegistryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Identity_schema_is_created_by_migrations()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name IN ('identity_accounts','identity_sessions','identity_roles','identity_events')", connection);
        Assert.Equal(4L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Empty_database_migrates_and_roundtrips_all_registry_models_and_lists()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var other = new RecordScope(scope.OrganizationId, Guid.NewGuid());
        var (actor, site) = await SeedScope(context, scope);
        var (otherActor, otherSite) = await SeedScope(context, other);
        var store = new RegistryStore(context);
        var first = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Pump A", AssetStatus.Active, actor, Now);
        var second = new AssetRecord(Guid.NewGuid(), scope, site, "A-02", "Pump B", AssetStatus.Planned, actor, Now);
        var hidden = new AssetRecord(Guid.NewGuid(), other, otherSite, "A-01", "Pump hidden", AssetStatus.Active, otherActor, Now);
        var profile = new EquipmentProfileRecord(Guid.NewGuid(), scope, first.Id, 1, "OEM profile", actor, Now);
        var edge = new EdgeRecord(Guid.NewGuid(), scope, site, "GW-01", "Gateway", actor, Now);

        store.Add(scope, first);
        store.Add(scope, second);
        store.Add(scope, profile);
        store.Add(scope, edge);
        var correlation = Guid.NewGuid();
        await store.SaveAsync(scope, correlation);
        store.Add(other, hidden);
        await store.SaveAsync(other, Guid.NewGuid());
        context.ChangeTracker.Clear();

        Assert.Null(await store.FindAsync<AssetRecord>(scope, hidden.Id));
        Assert.Equal("OEM profile", (await store.FindAsync<EquipmentProfileRecord>(scope, profile.Id))!.Name);
        Assert.Equal(site, (await store.FindAsync<EdgeRecord>(scope, edge.Id))!.SiteId);
        Assert.Equal("Site", (await store.FindAsync<SiteRecord>(scope, site))!.Name);
        Assert.Equal(4, await context.AuditEvents.CountAsync(x => x.CorrelationId == correlation));

        var reader = new AssetListReader(context);
        var page = await reader.ReadAsync(scope, new ListQuery(search: "Pump",
            audit: new AuditFilter(created: new DateRange(Now, Now.AddDays(1)), createdBy: actor)), status: AssetStatus.Active);
        Assert.Equal(2L, page.UnfilteredCount);
        Assert.Equal(1L, page.TotalCount);
        Assert.Equal(first.Id, Assert.Single(page.Items).Id);
        Assert.Equal(actor, Assert.Single(page.Items).CreatedBy);
        Assert.Empty((await reader.ReadAsync(scope, new ListQuery(page: 2))).Items);
        Assert.Empty((await reader.ReadAsync(scope, new ListQuery(search: "pump"))).Items);
        Assert.Throws<ArgumentException>(() => store.Add(scope, hidden));
    }

    [Fact]
    public async Task Upgrade_preserves_preexisting_data_and_adds_indexes()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.GetService<IMigrator>().MigrateAsync("20261220000100_RegistryBaseline");
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var (actor, site) = await SeedScope(context, scope);
        var asset = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Before upgrade", AssetStatus.Planned, actor, Now);
        var store = new RegistryStore(context);
        store.Add(scope, asset);
        await store.SaveAsync(scope, Guid.NewGuid());
        context.ChangeTracker.Clear();
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        Assert.Equal(2, (await context.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Equal("Before upgrade", (await store.FindAsync<AssetRecord>(scope, asset.Id))!.Name);

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_indexes WHERE schemaname='public' AND indexname='ix_assets_created_at'", connection);
        Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Database_rejects_duplicate_codes_and_cross_workspace_references()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var other = new RecordScope(scope.OrganizationId, Guid.NewGuid());
        var (actor, site) = await SeedScope(context, scope);
        var (otherActor, otherSite) = await SeedScope(context, other);
        var store = new RegistryStore(context);
        var parent = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Pump", AssetStatus.Active, actor, Now);
        store.Add(scope, parent);
        store.Add(scope, new EquipmentProfileRecord(Guid.NewGuid(), scope, parent.Id, 1, "Original", actor, Now));
        await store.SaveAsync(scope, Guid.NewGuid());

        store.Add(scope, new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Duplicate", AssetStatus.Active, actor, Now));
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)duplicate.InnerException!).SqlState);
        context.ChangeTracker.Clear();

        store.Add(scope, new AssetRecord(Guid.NewGuid(), scope, otherSite, "A-02", "Wrong site", AssetStatus.Active, actor, Now));
        var crossSite = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ((PostgresException)crossSite.InnerException!).SqlState);
        context.ChangeTracker.Clear();

        store.Add(scope, new EquipmentProfileRecord(Guid.NewGuid(), scope, parent.Id, 1, "Duplicate revision", actor, Now));
        var duplicateRevision = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)duplicateRevision.InnerException!).SqlState);
        context.ChangeTracker.Clear();

        store.Add(scope, new EdgeRecord(Guid.NewGuid(), scope, site, "GW-02", "Wrong actor", otherActor, Now));
        var crossActor = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ((PostgresException)crossActor.InnerException!).SqlState);
    }

    [Fact]
    public async Task List_filters_and_total_counts_apply_before_pagination_across_scopes()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var otherOrganization = new RecordScope(Guid.NewGuid(), scope.WorkspaceId);
        var (actor, site) = await SeedScope(context, scope);
        var (otherActor, otherSite) = await SeedScope(context, otherOrganization);
        var store = new RegistryStore(context);
        for (var i = 1; i <= 15; i++)
        {
            var asset = new AssetRecord(Guid.NewGuid(), scope, site, $"A-{i:00}", "Pump",
                AssetStatus.Active, actor, Now.AddMinutes(i));
            if (i <= 12)
                asset.UpdateDetails("Pump", AssetStatus.Active, actor, Now.AddHours(1), asset.Version);
            store.Add(scope, asset);
        }
        await store.SaveAsync(scope, Guid.NewGuid());
        store.Add(otherOrganization, new AssetRecord(Guid.NewGuid(), otherOrganization, otherSite,
            "A-00", "Pump", AssetStatus.Active, otherActor, Now));
        await store.SaveAsync(otherOrganization, Guid.NewGuid());
        var reader = new AssetListReader(context);
        var query = new ListQuery(page: 2, pageSize: 10, search: "Pump", descending: true,
            audit: new AuditFilter(created: new DateRange(Now, Now.AddHours(1)),
                updated: new DateRange(Now.AddHours(1), Now.AddHours(2)), updatedBy: actor));
        var result = await reader.ReadAsync(scope, query, AssetSortField.Code, AssetStatus.Active);
        Assert.Equal(15L, result.UnfilteredCount);
        Assert.Equal(12L, result.TotalCount);
        Assert.Equal(new[] { "A-02", "A-01" }, result.Items.Select(x => x.Code).ToArray());
    }

    [Fact]
    public async Task Database_concurrency_rejects_two_simultaneous_edits_and_audits_only_success()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var setup = database.Open();
        await setup.Database.MigrateAsync();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var (actor, site) = await SeedScope(setup, scope);
        var asset = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Before", AssetStatus.Planned, actor, Now);
        var setupStore = new RegistryStore(setup);
        setupStore.Add(scope, asset);
        await setupStore.SaveAsync(scope, Guid.NewGuid());

        await using var one = database.Open();
        await using var two = database.Open();
        var first = new RegistryStore(one);
        var second = new RegistryStore(two);
        var a = (await first.FindAsync<AssetRecord>(scope, asset.Id))!;
        var b = (await second.FindAsync<AssetRecord>(scope, asset.Id))!;
        a.UpdateDetails("Winner", AssetStatus.Active, actor, Now.AddMinutes(1), a.Version);
        b.UpdateDetails("Stale", AssetStatus.Inactive, actor, Now.AddMinutes(1), b.Version);
        await first.SaveAsync(scope, Guid.NewGuid());
        await Assert.ThrowsAsync<RecordVersionConflictException>(() => second.SaveAsync(scope, Guid.NewGuid()));

        await using var check = database.Open();
        Assert.Equal("Winner", (await new RegistryStore(check).FindAsync<AssetRecord>(scope, asset.Id))!.Name);
        Assert.Equal(2, await check.AuditEvents.CountAsync(x => x.TargetId == asset.Id));
    }

    private static async Task<(Guid Actor, Guid Site)> SeedScope(RegistryDbContext context, RecordScope scope)
    {
        var actor = Guid.NewGuid();
        var site = new SiteRecord(Guid.NewGuid(), scope, "S-01", "Site", actor, Now);
        context.Workspaces.Add(new WorkspaceRecord(scope));
        context.Actors.Add(new ActorRecord(actor, scope, ActorKind.Service, "Test principal"));
        await context.SaveChangesAsync();
        var store = new RegistryStore(context);
        store.Add(scope, site);
        await store.SaveAsync(scope, Guid.NewGuid());
        return (actor, site.Id);
    }

    private sealed class TestDatabase : IAsyncDisposable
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
}

