using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT34AuditIntegrityTests
{
    [Fact]
    public async Task Upgrade_preserves_audit_history_and_blocks_rewrites_even_under_the_schema_owner()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.GetService<IMigrator>().MigrateAsync("20261222000500_WorkspaceInvitations");
        await using var source = NpgsqlDataSource.Create(database.ConnectionString);
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var identity = new PostgresLocalIdentity(source, TimeProvider.System);
        await identity.BootstrapAsync(scope, "admin", "Existing admin", IdentityHarness.AdminPassword);
        var actor = await context.Actors.Select(a => a.Id).SingleAsync();
        var registryId = Guid.NewGuid();
        await using (var insert = source.CreateCommand("""
            INSERT INTO registry_audit_events(id,organization_id,workspace_id,actor_id,target_id,target_type,action,occurred_at,correlation_id)
            VALUES(@id,@org,@work,@actor,@actor,'AssetRecord','created',now(),gen_random_uuid());
            """))
        {
            insert.Parameters.AddWithValue("id", registryId);
            insert.Parameters.AddWithValue("org", scope.OrganizationId);
            insert.Parameters.AddWithValue("work", scope.WorkspaceId);
            insert.Parameters.AddWithValue("actor", actor);
            await insert.ExecuteNonQueryAsync();
        }
        await using var before = source.CreateCommand("SELECT id FROM identity_events WHERE action='bootstrap'");
        var bootstrapId = (Guid)(await before.ExecuteScalarAsync())!;
        await context.Database.MigrateAsync();

        foreach (var table in new[] { "identity_events", "registry_audit_events" })
        {
            await Denied(source, $"UPDATE {table} SET action='changed'");
            await Denied(source, $"DELETE FROM {table}");
        }
        // These four tables use statement guards; even a no-op mutation is rejected.
        await Denied(source, "UPDATE purged_observation_keys SET sequence=sequence WHERE false");
        await Denied(source, "DELETE FROM retention_schedule_runs WHERE false");
        foreach (var table in new[] { "identity_events", "registry_audit_events", "pilot_transitions",
                                      "stored_evidence_artifacts", "simulation_capture_usage", "purged_observation_keys",
                                      "retention_schedule_runs" })
            await Denied(source, $"TRUNCATE {table} CASCADE");

        await using var historical = source.CreateCommand("""
            SELECT (SELECT id FROM identity_events WHERE action='bootstrap'),
                   (SELECT id FROM registry_audit_events WHERE action='created')
            """);
        await using (var reader = await historical.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(bootstrapId, reader.GetGuid(0));
            Assert.Equal(registryId, reader.GetGuid(1));
        }
        Assert.IsType<IssuedSession>(await identity.SignInAsync("admin", IdentityHarness.AdminPassword));
        await using var count = source.CreateCommand("SELECT count(*) FROM identity_events WHERE action='login.succeeded'");
        Assert.Equal(1L, (long)(await count.ExecuteScalarAsync())!);
    }

    private static async Task Denied(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [Fact]
    public async Task Audited_privileged_asset_creation_uses_verified_actor_and_denied_mutations_cannot_append_registry_events()
    {
        await using var h = await IdentityHarness.CreateAsync();
        const string root = "/api/v1/identity";
        var role = await Read(h.Client, root + "/roles", new { name = "Read only", permissions = new[] { Permissions.RegistryRead } });
        var user = await Read(h.Client, root + "/users", new
        {
            username = "readonly", displayName = "Reader", password = IdentityHarness.AdminPassword,
            roleId = role.GetProperty("id").GetGuid()
        });
        var userId = user.GetProperty("id").GetGuid();
        var site = await Read(h.Client, "/api/v1/workspace/sites", new { code = "AUDIT", name = "Audit site" });
        var request = new
        {
            siteId = site.GetProperty("id").GetGuid(), code = "AUD-01", name = "Audit asset", status = "planned",
            actorId = userId, createdBy = userId, organizationId = Guid.NewGuid(), workspaceId = Guid.NewGuid()
        };
        var asset = await Read(h.Client, "/api/v1/assets/", request);
        var assetId = asset.GetProperty("id").GetGuid();
        var login = await Read(h.Anonymous, root + "/login", new { username = "readonly", password = IdentityHarness.AdminPassword });
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.PostAsJsonAsync("/api/v1/assets/", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.PostAsJsonAsync(root + "/roles", new
        {
            name = "Escalate", permissions = new[] { Permissions.IdentityManage }
        })).StatusCode);
        await using var command = h.Source.CreateCommand("""
            SELECT organization_id,workspace_id,actor_id,action FROM registry_audit_events
            WHERE target_id=@asset OR actor_id=@reader
            """);
        command.Parameters.AddWithValue("asset", assetId);
        command.Parameters.AddWithValue("reader", userId);
        await using var rows = await command.ExecuteReaderAsync();
        Assert.True(await rows.ReadAsync());
        Assert.Equal(h.Scope.OrganizationId, rows.GetGuid(0));
        Assert.Equal(h.Scope.WorkspaceId, rows.GetGuid(1));
        Assert.Equal(h.AdminId, rows.GetGuid(2));
        Assert.Equal("created", rows.GetString(3));
        Assert.False(await rows.ReadAsync());
    }

    private static async Task<JsonElement> Read(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    }
}
