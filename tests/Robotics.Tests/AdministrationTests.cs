using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class AdministrationTests
{
    private const string Root = "/api/v1/identity";
    private const string Password = "User account test password 204";
    private static async Task<JsonElement> Created(HttpClient client, string resource, object body)
    {
        using var response = await client.PostAsJsonAsync($"{Root}/{resource}", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Account_edits_are_versioned_and_disabled_or_deleted_credentials_stay_revoked()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var client = h.Client;
        var role = await Created(client, "roles", new { name = "Readers", permissions = new[] { "registry.read" } });
        var roleId = role.GetProperty("id").GetGuid();
        var request = new { username = "worker", displayName = "Worker", password = Password, roleId };
        var user = await Created(client, "users", request);
        var id = user.GetProperty("id").GetGuid();
        var version = user.GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{Root}/users", request)).StatusCode);
        var login = await h.Anonymous.PostAsJsonAsync($"{Root}/login", new { username = "worker", password = Password });
        var session = await login.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>();
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.PostAsJsonAsync($"{Root}/users", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"{Root}/roles/{roleId}?version={role.GetProperty("version")}")).StatusCode);
        var path = $"{Root}/users/{id}";
        var edit = new { displayName = "Worker II", roleId, enabled = false, version };
        using var disabled = await client.PutAsJsonAsync(path, edit);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        var next = (await disabled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetGuid();
        Assert.NotEqual(version, next);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(path, edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync($"{Root}/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{Root}/login", request)).StatusCode);
        using var enabled = await client.PutAsJsonAsync(path, new { displayName = "Worker II", roleId, enabled = true, version = next });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync($"{Root}/me")).StatusCode);
        var current = (await enabled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{path}?version={current}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync($"{Root}/login", request)).StatusCode);
        await using var audit = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events WHERE actor_id = @actor AND target_id = @id
                AND action IN ('user.created', 'user.disabled', 'user.enabled', 'user.deleted')
            """);
        audit.Parameters.AddWithValue("actor", h.AdminId);
        audit.Parameters.AddWithValue("id", id);
        Assert.Equal(4L, (long)(await audit.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Last_administrator_survives_disable_delete_and_role_demotion()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var user = $"{Root}/users/{h.AdminId}";
        var role = $"{Root}/roles/{h.AdminRoleId}";
        var version = (await h.Client.GetFromJsonAsync<JsonElement>(user)).GetProperty("version").GetGuid();
        var roleVersion = (await h.Client.GetFromJsonAsync<JsonElement>(role)).GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync(user,
            new { displayName = "Admin", enabled = false, roleId = h.AdminRoleId, version })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.DeleteAsync($"{user}?version={version}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync(role,
            new { name = "New role", permissions = new[] { "registry.read" }, version = roleVersion })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync(role)).StatusCode);
    }

    [Fact]
    public async Task Role_input_is_allowlisted_and_edits_and_deletes_require_current_version()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var path = $"{Root}/roles";
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync(path,
            new { name = "Invalid", permissions = new[] { "unknown" } })).StatusCode);
        var role = await Created(h.Client, "roles", new { name = "Reviewers", permissions = new[] { "registry.read" } });
        var id = role.GetProperty("id").GetGuid();
        var version = role.GetProperty("version").GetGuid();
        var edit = new { name = "Analysts", permissions = new[] { "kinematics.use" }, version };
        using var update = await h.Client.PutAsJsonAsync($"{path}/{id}", edit);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var next = (await update.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync($"{path}/{id}", edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.DeleteAsync($"{path}/{id}?version={version}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync($"{path}/{id}?version={next}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync($"{path}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Repeated_failures_are_limited_across_connections_and_lock_expires()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var path = $"{Root}/login";
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.PostAsJsonAsync(path,
                new { username = "admin", password = "wrong" })).StatusCode);
        var login = new { username = "admin", password = IdentityHarness.AdminPassword };
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.PostAsJsonAsync(path, login)).StatusCode);
        await using var expire = h.Source.CreateCommand("UPDATE identity_accounts SET locked_until=now()-interval '1 minute'");
        await expire.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.PostAsJsonAsync(path, login)).StatusCode);
    }

    [Fact]
    public async Task Profile_edits_require_the_current_version_and_templates_are_available_to_administrators()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var templates = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/role-templates");
        Assert.Contains(templates.EnumerateArray(), x => x.GetProperty("name").GetString() == "Viewer");
        var profile = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/profile");
        Assert.Equal("admin", profile.GetProperty("username").GetString());
        var edit = new { displayName = "Shift lead", version = profile.GetProperty("version").GetGuid() };
        Assert.Equal(HttpStatusCode.OK, (await h.Client.PutAsJsonAsync($"{Root}/me", edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync($"{Root}/me", edit)).StatusCode);
        var updated = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/me");
        Assert.Equal("Shift lead", updated.GetProperty("displayName").GetString());
        Assert.False(updated.GetProperty("isService").GetBoolean());
    }

    [Fact]
    public async Task Simultaneous_admin_removals_always_leave_an_enabled_administrator()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var roleId = h.AdminRoleId;
        var other = await Created(h.Client, "users", new { username = "second", displayName = "Second", password = Password, roleId });
        var current = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/users/{h.AdminId}");
        var results = await Task.WhenAll(new[] { current, other }.Select(row =>
            h.Client.PutAsJsonAsync($"{Root}/users/{row.GetProperty("id")}", new
            {
                displayName = "Former", roleId, enabled = false, version = row.GetProperty("version").GetGuid()
            })));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
        await using var check = h.Source.CreateCommand("SELECT count(*) FROM identity_accounts WHERE enabled");
        Assert.Equal(1L, (long)(await check.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Granting_a_role_invalidates_old_sessions_and_pending_recovery_credentials()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await Created(h.Client, "roles", new { name = "Staff", permissions = Array.Empty<string>() });
        var roleId = role.GetProperty("id").GetGuid();
        var user = await Created(h.Client, "users",
            new { username = "workman", displayName = "Worker", password = Password, roleId });
        var userId = user.GetProperty("id").GetGuid();
        var login = new { username = "workman", password = Password };
        using var response = await h.Anonymous.PostAsJsonAsync($"{Root}/login", login);
        var session = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>();
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.GetAsync("/api/v1/assets/")).StatusCode);
        using var recovery = await h.Client.PostAsync($"{Root}/users/{userId}/recovery", null);
        var token = (await recovery.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var edit = new { name = "Staff", permissions = new[] { "registry.read" }, version = role.GetProperty("version").GetGuid() };
        Assert.Equal(HttpStatusCode.OK, (await h.Client.PutAsJsonAsync($"{Root}/roles/{roleId}", edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync("/api/v1/assets/")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Anonymous.PostAsJsonAsync($"{Root}/password/reset",
            new { token, newPassword = "Unusable old reset credential" })).StatusCode);
        using var fresh = await h.Anonymous.PostAsJsonAsync($"{Root}/login", login);
        var replacement = await fresh.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>();
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", replacement!.Token);
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync("/api/v1/assets/")).StatusCode);
        var reassign = new { roleId = h.AdminRoleId, displayName = "Team Lead", enabled = true, version = user.GetProperty("version").GetGuid() };
        Assert.Equal(HttpStatusCode.OK, (await h.Client.PutAsJsonAsync($"{Root}/users/{userId}", reassign)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync($"{Root}/users")).StatusCode);
    }

    [Fact]
    public async Task Profile_edits_ignore_client_supplied_roles_and_audit_principals()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await Created(h.Client, "roles", new { name = "Reader", permissions = new[] { "registry.read" } });
        var roleId = role.GetProperty("id").GetGuid();
        var user = await Created(h.Client, "users",
            new { username = "reader", displayName = "Reader", password = Password, roleId });
        using var response = await h.Anonymous.PostAsJsonAsync($"{Root}/login", new { username = "reader", password = Password });
        var session = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>();
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        var id = user.GetProperty("id").GetGuid();
        var edit = new { displayName = "Reader II", version = user.GetProperty("version").GetGuid(),
            roleId = h.AdminRoleId, updatedBy = h.AdminId, id = h.AdminId };
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.PutAsJsonAsync($"{Root}/me", edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.GetAsync($"{Root}/users")).StatusCode);
        var updated = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/users/{id}");
        Assert.Equal(roleId, updated.GetProperty("roleId").GetGuid());
        Assert.Equal(id, updated.GetProperty("updatedBy").GetGuid());
        Assert.Equal("Reader II", updated.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Credential_rate_limit_is_shared_across_actions_and_ignores_untrusted_forwarded_headers()
    {
        await using var h = await IdentityHarness.CreateAsync();
        // Harness setup signs in once. Use the rest of the window on invalid reset requests.
        for (var i = 1; i < 20; i++)
        {
            h.Anonymous.DefaultRequestHeaders.Remove("X-Forwarded-For");
            h.Anonymous.DefaultRequestHeaders.Add("X-Forwarded-For", $"192.0.2.{i}");
            using var reset = await h.Anonymous.PostAsJsonAsync($"{Root}/password/reset", new { token = "invalid", newPassword = Password });
            Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        }
        using var login = await h.Anonymous.PostAsJsonAsync($"{Root}/login",
            new { username = "admin", password = IdentityHarness.AdminPassword });
        Assert.Equal(HttpStatusCode.TooManyRequests, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync($"{Root}/me")).StatusCode);
    }
}
