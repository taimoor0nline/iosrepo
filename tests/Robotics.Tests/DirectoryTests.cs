using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class DirectoryTests
{
    private const string Root = "/api/v1/identity";

    [Fact]
    public async Task Generated_identity_document_requires_authentication_and_is_only_mapped_in_development()
    {
        const string path = "/openapi/v1.json";
        await using var dev = await IdentityHarness.CreateAsync(development: true);
        Assert.Equal(HttpStatusCode.Unauthorized, (await dev.Anonymous.GetAsync(path)).StatusCode);
        var document = await dev.Client.GetFromJsonAsync<JsonElement>(path);
        var operations = document.GetProperty("paths");
        Assert.True(operations.GetProperty($"{Root}/login").TryGetProperty("post", out _));
        Assert.True(operations.GetProperty($"{Root}/password/reset").TryGetProperty("post", out _));
        Assert.True(operations.GetProperty($"{Root}/role-templates").TryGetProperty("get", out _));
        await using var production = await IdentityHarness.CreateAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await production.Client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Directory_projects_only_public_fields_and_enforces_current_administrator_permission()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var client = h.Client;
        var permissions = await client.GetFromJsonAsync<string[]>($"{Root}/permissions");
        Assert.Contains("registry.read", permissions);
        Assert.Contains("identity.manage", permissions);
        var role = await Create(client, "roles", new { name = "Inspection team", permissions = new[] { "registry.read" } });
        var roleId = role.GetProperty("id").GetGuid();
        const string password = "Read-only inspection account 1024";
        var user = await Create(client, "users", new { username = "inspector.1", displayName = "Inspector One", password, roleId });
        var userId = user.GetProperty("id").GetGuid();
        var detail = await client.GetFromJsonAsync<JsonElement>($"{Root}/users/{userId}");
        Assert.Equal(userId, detail.GetProperty("id").GetGuid());
        Assert.Equal("Inspection team", detail.GetProperty("roleName").GetString());
        Assert.Equal(roleId, detail.GetProperty("roleId").GetGuid());
        Assert.Equal(h.AdminId, detail.GetProperty("createdBy").GetGuid());
        Assert.Equal(h.AdminId, detail.GetProperty("updatedBy").GetGuid());
        Assert.Equal(user.GetProperty("version").GetGuid(), detail.GetProperty("version").GetGuid());
        Assert.Equal(new[] { "additionalRoleIds", "additionalRoleNames", "createdAt", "createdBy", "displayName", "enabled", "id", "roleId", "roleName",
            "updatedAt", "updatedBy", "username", "version" },
            detail.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var roleDetail = await client.GetFromJsonAsync<JsonElement>($"{Root}/roles/{roleId}");
        Assert.Equal("registry.read", Assert.Single(roleDetail.GetProperty("permissions").EnumerateArray()).GetString());
        Assert.Equal(h.AdminId, roleDetail.GetProperty("createdBy").GetGuid());
        var at = Uri.EscapeDataString(detail.GetProperty("createdAt").GetString()!);
        var query = $"{Root}/users?search=Inspector%20One&status=enabled&sortBy=displayName&createdBy={h.AdminId}&updatedBy={h.AdminId}";
        var users = await client.GetFromJsonAsync<JsonElement>($"{query}&createdFrom={at}");
        Assert.Equal(1L, users.GetProperty("totalCount").GetInt64());
        Assert.Equal(2L, users.GetProperty("unfilteredCount").GetInt64());
        Assert.Equal(userId, Assert.Single(users.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(0L, (await client.GetFromJsonAsync<JsonElement>($"{query}&createdToExclusive={at}")).GetProperty("totalCount").GetInt64());
        var changed = Uri.EscapeDataString(detail.GetProperty("updatedAt").GetString()!);
        Assert.Equal(0L, (await client.GetFromJsonAsync<JsonElement>($"{query}&updatedToExclusive={changed}")).GetProperty("totalCount").GetInt64());
        Assert.Equal(0L, (await client.GetFromJsonAsync<JsonElement>($"{Root}/users?status=disabled")).GetProperty("totalCount").GetInt64());

        var login = await client.PostAsJsonAsync($"{Root}/login", new { username = "inspector.1", password });
        login.EnsureSuccessStatusCode();
        var session = await login.Content.ReadFromJsonAsync<IssuedSession>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        foreach (var path in new[] { "users", $"users/{userId}", "roles", $"roles/{roleId}", "permissions" })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Root}/{path}")).StatusCode);
    }

    [Fact]
    public async Task Role_pagination_filters_before_counting_and_rejects_invalid_queries()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var client = h.Client;
        var baseline = await client.GetFromJsonAsync<JsonElement>($"{Root}/roles");
        var baselineCount = baseline.GetProperty("unfilteredCount").GetInt64();
        for (var i = 1; i <= 12; i++)
            await Create(client, "roles", new { name = $"Team {i:00}", permissions = new[] { "registry.read" } });
        var result = await client.GetFromJsonAsync<JsonElement>(
            $"{Root}/roles?search=Team&sortBy=name&sortDirection=desc&page=2&pageSize=10&createdBy={h.AdminId}&updatedBy={h.AdminId}");
        Assert.Equal(12L, result.GetProperty("totalCount").GetInt64());
        Assert.Equal(baselineCount + 12, result.GetProperty("unfilteredCount").GetInt64());
        Assert.Equal(new[] { "Team 02", "Team 01" }, result.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()));
        var empty = await client.GetFromJsonAsync<JsonElement>($"{Root}/roles?search=Team&page=3&pageSize=10");
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        Assert.Equal(12L, empty.GetProperty("totalCount").GetInt64());
        Assert.Equal(baselineCount + 12, empty.GetProperty("unfilteredCount").GetInt64());
        foreach (var query in new[] { "users?sortBy=passwordHash", "users?status=active", "roles?status=disabled",
            "users?page=1&page=2", "roles?sortBy=username", "roles?pageSize=500", "roles?updatedFrom=2026-01-01" })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Root}/{query}")).StatusCode);
    }

    [Fact]
    public async Task Directory_counts_and_details_exclude_other_organizations_and_workspaces()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var client = h.Client;
        var baseline = await client.GetFromJsonAsync<JsonElement>($"{Root}/roles");
        foreach (var (org, workspace) in new[] { (h.Scope.OrganizationId, Guid.NewGuid()), (Guid.NewGuid(), h.Scope.WorkspaceId) })
        {
            var user = Guid.NewGuid();
            var role = Guid.NewGuid();
            await using var seed = h.Source.CreateCommand("""
                INSERT INTO workspace_scopes(organization_id, workspace_id) VALUES (@org, @workspace);
                INSERT INTO actors(organization_id, workspace_id, id, kind, display_name)
                VALUES (@org, @workspace, @user, 0, 'Foreign subject');
                INSERT INTO identity_roles(organization_id, workspace_id, id, name, permissions,
                    created_by, created_at, updated_by, updated_at, version)
                VALUES (@org, @workspace, @role, 'Foreign group', ARRAY['registry.read'],
                    @user, now(), @user, now(), @role);
                INSERT INTO identity_accounts(organization_id, workspace_id, id, username, password_hash, password_salt,
                    role_id, enabled, created_by, created_at, updated_by, updated_at, version)
                SELECT @org, @workspace, @user, @username, password_hash, password_salt, @role, true,
                    @user, now(), @user, now(), @user FROM identity_accounts WHERE id=@admin;
                """);
            seed.Parameters.AddWithValue("org", org);
            seed.Parameters.AddWithValue("workspace", workspace);
            seed.Parameters.AddWithValue("user", user);
            seed.Parameters.AddWithValue("role", role);
            seed.Parameters.AddWithValue("username", user.ToString("N"));
            seed.Parameters.AddWithValue("admin", h.AdminId);
            await seed.ExecuteNonQueryAsync();
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Root}/users/{user}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Root}/roles/{role}")).StatusCode);
        }
        var users = await client.GetFromJsonAsync<JsonElement>($"{Root}/users?search=Foreign");
        var roles = await client.GetFromJsonAsync<JsonElement>($"{Root}/roles?search=Foreign");
        Assert.Equal(1L, users.GetProperty("unfilteredCount").GetInt64());
        Assert.Equal(0L, users.GetProperty("totalCount").GetInt64());
        Assert.Equal(baseline.GetProperty("unfilteredCount").GetInt64(), roles.GetProperty("unfilteredCount").GetInt64());
        Assert.Equal(0L, roles.GetProperty("totalCount").GetInt64());
    }

    private static async Task<JsonElement> Create(HttpClient client, string resource, object body)
    {
        using var response = await client.PostAsJsonAsync($"{Root}/{resource}", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
