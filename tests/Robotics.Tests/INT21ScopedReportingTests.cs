using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Edge;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT21ScopedReportingTests
{
    [Fact]
    public async Task Fleet_pages_count_assets_without_repeating_the_telemetry_query()
    {
        await using var f = await Fixture.CreateAsync();
        var main = await f.Site("NORTH");
        var remote = await f.Site("SOUTH");
        for (var i = 0; i < 13; i++)
            await f.Asset(i == 12 ? remote : main, $"M-{i:D2}");

        var commands = new List<string>();
        await using var db = new RegistryDbContext(new DbContextOptionsBuilder<RegistryDbContext>()
            .UseNpgsql(f.H.ConnectionString)
            .LogTo(commands.Add, new[] { RelationalEventId.CommandExecuted }).Options);
        var fleet = new PostgresFleetOverview(db, TimeProvider.System);
        Task<PageResult<FleetEntry>> Page(ListQuery query, string sort = null) =>
            fleet.ListAsync(f.H.Scope, new DirectoryFilters(query, sort, null), CancellationToken.None);

        var second = await Page(new ListQuery(2, 10, descending: true), "code");
        Assert.Equal(13, second.TotalCount);
        Assert.Equal(13, second.UnfilteredCount);
        Assert.Equal(new[] { "M-02", "M-01", "M-00" }, second.Items.Select(x => x.Code));
        Assert.Single(commands, sql => sql.Contains("observation_channels"));

        var hidden = await Page(new ListQuery(audit: new AuditFilter(createdBy: Guid.NewGuid())));
        Assert.Empty(hidden.Items);
        Assert.Equal(0, hidden.TotalCount);
        Assert.Equal(13, hidden.UnfilteredCount);
        var siteSearch = await Page(new ListQuery(search: "south"), "retrofitProjects");
        Assert.Equal("M-12", Assert.Single(siteSearch.Items).Code);
        Assert.Equal(1, siteSearch.TotalCount);
        Assert.Equal(13, siteSearch.UnfilteredCount);
    }

    [Fact]
    public async Task Readiness_requires_the_application_migrations_and_recovers_after_upgrade()
    {
        await using var h = await IdentityHarness.CreateAsync();
        await using var context = new RegistryDbContext(
            new DbContextOptionsBuilder<RegistryDbContext>()
                .UseNpgsql(h.ConnectionString).Options);
        var migrator = context.GetService<IMigrator>();
        var versions = context.Database.GetMigrations().ToArray();
        await migrator.MigrateAsync(versions[^2]);
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync("/health/live")).StatusCode);
        using var pending = await h.Anonymous.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, pending.StatusCode);
        Assert.DoesNotContain(versions[^1], await pending.Content.ReadAsStringAsync());
        await migrator.MigrateAsync();
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task Readiness_and_fleet_recover_after_disposable_database_refuses_connections()
    {
        await using var h = await IdentityHarness.CreateAsync(false, "--Logging:LogLevel:Default=Critical");
        var name = new NpgsqlConnectionStringBuilder(h.ConnectionString).Database!;
        Assert.Matches("^axonforge_r02_[0-9a-f]{32}$", name);
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("AXONFORGE_TEST_POSTGRES"))
        {
            Pooling = false
        };
        Assert.NotEqual(settings.Database, name);
        await using var control = new NpgsqlConnection(settings.ConnectionString);
        await control.OpenAsync();
        // Only the per-test database created by IdentityHarness changes availability.
        // Its data sources disable pooling, so this needs no backend termination.
        async Task AllowConnections(bool enabled)
        {
            await using var command = new NpgsqlCommand(
                $"ALTER DATABASE \"{name}\" WITH ALLOW_CONNECTIONS {(enabled ? "true" : "false")}", control);
            await command.ExecuteNonQueryAsync();
        }

        const string fleet = "/api/v1/fleet";
        const string ready = "/health/ready";
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync(ready)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync(fleet)).StatusCode);
        try
        {
            await AllowConnections(false);
            Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync("/health/live")).StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await h.Anonymous.GetAsync(ready)).StatusCode);
            using var response = await h.Client.GetAsync(fleet);
            Assert.InRange((int)response.StatusCode, 500, 599);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.DoesNotContain("\"items\"", await response.Content.ReadAsStringAsync());
        }
        finally
        {
            await AllowConnections(true);
        }
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync(ready)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync(fleet)).StatusCode);
    }

    [Fact]
    public async Task Reporting_indexes_upgrade_downgrade_and_reapply_cleanly()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        var migrator = context.GetService<IMigrator>();
        const string previous = "20261221003400_CommercialUsageDelivery";
        const string indexes = "20261221003500_ScopedReportingIndexes";
        await using var query = new NpgsqlCommand("""
            SELECT count(*) FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            WHERE i.indisvalid AND i.indisready AND c.relnamespace = 'public'::regnamespace
              AND c.relname IN ('ix_channels_asset_lifecycle','ix_open_advisories_rule',
                                'ix_active_projects_profile','ix_reviewed_validation_revision')
            """, connection);
        await migrator.MigrateAsync(previous);
        Assert.Equal(0L, (long)(await query.ExecuteScalarAsync())!);
        await migrator.MigrateAsync(indexes);
        Assert.Equal(4L, (long)(await query.ExecuteScalarAsync())!);
        await migrator.MigrateAsync(previous);
        Assert.Equal(0L, (long)(await query.ExecuteScalarAsync())!);
        await migrator.MigrateAsync(indexes);
        Assert.Equal(4L, (long)(await query.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Concurrent_fleet_and_capacity_reads_isolate_fixture_samples_across_sibling_workspaces()
    {
        await using var f = await Fixture.CreateAsync();
        var site = await f.Site("SCOPED");
        var asset = await f.Asset(site, "MONITOR");
        var gateway = await f.Gateway(site, "GW-21");
        var draft = await Read(await f.H.Client.PostAsJsonAsync(Channels, Mapping(asset, gateway.Id)));
        var channel = draft.GetProperty("id").GetGuid();
        var approved = await Read(await f.H.Client.PostAsJsonAsync(Channels + "/" + channel + "/approve",
            new { version = draft.GetProperty("version").GetGuid(), approvalReference = "SOFTWARE-FIXTURE" }));
        var revision = approved.GetProperty("version").GetGuid();
        var start = DateTimeOffset.UtcNow.AddMinutes(-20);
        var samples = Enumerable.Range(1, 10).Select(i => new
        {
            channelId = channel, approvedRevision = revision, sequence = i, value = i * 1.5,
            quality = i == 1 ? "good" : "uncertain", observedAt = start.AddSeconds(5 * i)
        }).ToArray();
        await Read(await f.Send(HttpMethod.Post, "/api/v1/edge/observations", gateway.Token, new { samples }));

        var sibling = new RecordScope(f.H.Scope.OrganizationId, Guid.NewGuid());
        await new PostgresLocalIdentity(f.H.Source, TimeProvider.System).ProvisionAsync(
            sibling, "Organization", "Sibling", "int21-sibling", "Admin", IdentityHarness.AdminPassword);
        var login = await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new { username = "int21-sibling", password = IdentityHarness.AdminPassword }));
        using var other = new HttpClient { BaseAddress = f.H.Client.BaseAddress };
        other.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("token").GetString());
        const string fleet = "/api/v1/fleet?sortBy=code&status=fixture-only";
        const string capacity = "/api/v1/telemetry-retention/capacity";
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.H.Anonymous.GetAsync(fleet)).StatusCode);

        // Keep connection pressure predictable even when other integration tests run in parallel.
        for (var round = 0; round < 4; round++)
        {
            var replies = await Task.WhenAll(f.H.Client.GetAsync(fleet), other.GetAsync(fleet),
                f.H.Client.GetAsync(capacity), other.GetAsync(capacity));
            var local = await Read(replies[0]);
            var foreign = await Read(replies[1]);
            var row = Assert.Single(local.GetProperty("items").EnumerateArray());
            Assert.Equal(asset, row.GetProperty("id").GetGuid());
            Assert.Equal("fixture-only", row.GetProperty("dataStatus").GetString());
            Assert.Equal(1, row.GetProperty("approvedChannels").GetInt32());
            Assert.Equal(0, row.GetProperty("measuredChannels").GetInt32());
            Assert.Equal(samples[0].observedAt.ToUnixTimeMilliseconds(),
                row.GetProperty("lastGoodFixtureAt").GetDateTimeOffset().ToUnixTimeMilliseconds());
            Assert.Equal(0, foreign.GetProperty("totalCount").GetInt32());
            Assert.Empty(foreign.GetProperty("items").EnumerateArray());
            Assert.Equal(10, (await Read(replies[2])).GetProperty("fixtureReceived").GetInt32());
            Assert.Equal(0, (await Read(replies[3])).GetProperty("fixtureReceived").GetInt32());
        }
    }
}
