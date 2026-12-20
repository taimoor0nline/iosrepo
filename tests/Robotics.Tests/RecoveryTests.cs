using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class RecoveryTests
{
    private const string Api = "/api/v1/identity";
    private const string Original = "Only for recovery tests - 236";
    private const string Replacement = "New phrase for testing - 927";

    [Fact]
    public async Task Password_change_verifies_current_secret_and_ends_all_sessions()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var change = new { currentPassword = IdentityHarness.AdminPassword, newPassword = Replacement };
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await h.Anonymous.PostAsJsonAsync($"{Api}/password/change", change)).StatusCode);
        using var another = await SignIn(h, "admin", IdentityHarness.AdminPassword);
        var denied = await h.Client.PostAsJsonAsync($"{Api}/password/change",
            new { currentPassword = "wrong", newPassword = Replacement });
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await another.GetAsync($"{Api}/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.PostAsJsonAsync($"{Api}/password/change", change)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Client.GetAsync($"{Api}/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await another.GetAsync($"{Api}/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.PostAsJsonAsync($"{Api}/login",
            new { username = "admin", password = IdentityHarness.AdminPassword })).StatusCode);
        using var refreshed = await SignIn(h, "admin", Replacement);
        Assert.Equal(HttpStatusCode.OK, (await refreshed.GetAsync($"{Api}/me")).StatusCode);

        await using var audit = h.Source.CreateCommand("""
            SELECT count(DISTINCT action) FROM identity_events WHERE action IN ('password.change.denied','password.changed')
              AND actor_id = @actor AND target_id = @actor
            """);
        audit.Parameters.AddWithValue("actor", h.AdminId);
        Assert.Equal(2L, (long)(await audit.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Recovery_requires_admin_and_stores_only_a_digest_and_one_live_token()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var id = await NewUser(h);
        using var user = await SignIn(h, "worker", Original);
        var path = $"{Api}/users/{id}/recovery";
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.PostAsync(path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync($"{Api}/users/{h.AdminId}/recovery", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Client.PostAsync($"{Api}/users/{h.AdminId}/recovery", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsync($"{Api}/users/{Guid.NewGuid()}/recovery", null)).StatusCode);
        var previous = await Issue(h, id);
        var token = await Issue(h, id);
        Assert.NotEqual(previous, token);
        await using (var read = h.Source.CreateCommand("SELECT encode(recovery_hash,'hex') FROM identity_accounts WHERE id=@id"))
        {
            read.Parameters.AddWithValue("id", id);
            var digest = Assert.IsType<string>(await read.ExecuteScalarAsync());
            Assert.NotEqual(token, digest);
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(h, previous));
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(h, token, "short"));
        Assert.Equal(HttpStatusCode.NoContent, await Reset(h, token));
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(h, token, Original));
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync($"{Api}/me")).StatusCode);
        using var fresh = await SignIn(h, "worker", Replacement);
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync($"{Api}/me")).StatusCode);
        await using var audit = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events WHERE target_id=@id AND
              ((action='recovery.issued' AND actor_id=@admin) OR (action='password.reset' AND actor_id=@id))
            """);
        audit.Parameters.AddWithValue("id", id);
        audit.Parameters.AddWithValue("admin", h.AdminId);
        Assert.Equal(3L, (long)(await audit.ExecuteScalarAsync())!);
        await using var rejected = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events WHERE action='password.reset.denied' AND actor_id IS NULL
            """);
        Assert.Equal(3L, (long)(await rejected.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Recovery_refuses_expired_disabled_and_pre_password_change_tokens()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var id = await NewUser(h);
        using var user = await SignIn(h, "worker", Original);
        var token = await Issue(h, id);
        await using (var expire = h.Source.CreateCommand("""
            UPDATE identity_accounts SET recovery_expires_at=now()-interval '1 minute' WHERE id=@id
            """))
        {
            expire.Parameters.AddWithValue("id", id);
            await expire.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(h, token));
        token = await Issue(h, id);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync($"{Api}/password/change",
            new { currentPassword = Original, newPassword = Replacement })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(h, token, Original));
        token = await Issue(h, id);
        await using (var disable = h.Source.CreateCommand("UPDATE identity_accounts SET enabled=false WHERE id=@id"))
        {
            disable.Parameters.AddWithValue("id", id);
            await disable.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Reset(h, token, Original));
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsync($"{Api}/users/{id}/recovery", null)).StatusCode);
    }

    [Fact]
    public async Task Only_one_concurrent_reset_can_consume_a_token()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var token = await Issue(h, await NewUser(h));
        var results = await Task.WhenAll(Reset(h, token), Reset(h, token, "Another long passphrase"));
        Assert.Single(results, result => result == HttpStatusCode.NoContent);
        Assert.Single(results, result => result == HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Service_tokens_never_authenticate_a_password_change_or_create_a_recovery_target()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await h.Client.PostAsJsonAsync($"{Api}/roles", new { name = "Telemetry", permissions = new[] { "registry.read" } });
        var roleId = (await Json(role)).GetProperty("id").GetGuid();
        var service = await Json(await h.Client.PostAsJsonAsync($"{Api}/services",
            new { username = "collector", displayName = "Collector", roleId }));
        var id = service.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsync($"{Api}/users/{id}/recovery", null)).StatusCode);
        using var client = new HttpClient { BaseAddress = h.Client.BaseAddress };
        var token = service.GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"{Api}/password/change",
            new { currentPassword = token, newPassword = Replacement })).StatusCode);
    }

    [Fact]
    public async Task Offline_recovery_is_scope_bound_and_restores_access_to_a_locked_administrator()
    {
        await using var h = await IdentityHarness.CreateAsync();
        await NewUser(h);
        IOfflinePasswordRecovery recovery = new PostgresPasswordRecovery(h.Source, TimeProvider.System);
        var other = new RecordScope(h.Scope.OrganizationId, Guid.NewGuid());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => recovery.IssueOfflineAsync(other, "admin"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => recovery.IssueOfflineAsync(h.Scope, "worker"));
        await using (var locked = h.Source.CreateCommand("""
            UPDATE identity_accounts SET failed_attempts=5, locked_until=now()+interval '1 hour' WHERE id=@id
            """))
        {
            locked.Parameters.AddWithValue("id", h.AdminId);
            await locked.ExecuteNonQueryAsync();
        }
        var grant = await recovery.IssueOfflineAsync(h.Scope, "Admin");
        Assert.Equal(HttpStatusCode.NoContent, await Reset(h, grant.Token));
        using var admin = await SignIn(h, "admin", Replacement);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Api}/me")).StatusCode);
        await using var audit = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events WHERE action='recovery.offline-issued'
                AND actor_id IS NULL AND target_id=@id
            """);
        audit.Parameters.AddWithValue("id", h.AdminId);
        Assert.Equal(1L, (long)(await audit.ExecuteScalarAsync())!);
    }

    private static async Task<Guid> NewUser(IdentityHarness h)
    {
        var role = await h.Client.PostAsJsonAsync($"{Api}/roles", new { name = "Local reader", permissions = new[] { "registry.read" } });
        var roleId = (await Json(role)).GetProperty("id").GetGuid();
        var result = await h.Client.PostAsJsonAsync($"{Api}/users", new
        {
            username = "worker", displayName = "Worker", password = Original, roleId
        });
        return (await Json(result)).GetProperty("id").GetGuid();
    }

    private static async Task<HttpClient> SignIn(IdentityHarness h, string username, string password)
    {
        var response = await h.Anonymous.PostAsJsonAsync($"{Api}/login", new { username, password });
        var token = (await Json(response)).GetProperty("token").GetString();
        var client = new HttpClient { BaseAddress = h.Client.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<string> Issue(IdentityHarness h, Guid id)
    {
        var response = await h.Client.PostAsync($"{Api}/users/{id}/recovery", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var issued = await Json(response);
        Assert.True(issued.GetProperty("expiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        return issued.GetProperty("token").GetString()!;
    }

    private static async Task<HttpStatusCode> Reset(IdentityHarness h, string token, string newPassword = Replacement) =>
        (await h.Anonymous.PostAsJsonAsync($"{Api}/password/reset", new { token, newPassword })).StatusCode;

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
}
