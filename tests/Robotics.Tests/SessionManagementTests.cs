using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Robotics.Tests;

public sealed class SessionManagementTests
{
    private const string Root = "/api/v1/identity";
    private const string Sessions = Root + "/sessions";

    [Fact]
    public async Task Self_service_lists_only_active_sessions_without_secrets_and_can_revoke_another_login()
    {
        await using var h = await IdentityHarness.CreateAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Sessions)).StatusCode);
        using var other = await SignIn(h, "admin", IdentityHarness.AdminPassword);
        var page = await h.Client.GetFromJsonAsync<JsonElement>($"{Sessions}?pageSize=10&sortBy=expiresAt&sortDirection=asc");
        Assert.Equal(2L, page.GetProperty("unfilteredCount").GetInt64());
        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.Single(items, s => s.GetProperty("isCurrent").GetBoolean());
        var target = Assert.Single(items, s => !s.GetProperty("isCurrent").GetBoolean());
        Assert.Equal(new[] { "expiresAt", "id", "isCurrent", "issuedAt" },
            target.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal));
        var next = await h.Client.GetFromJsonAsync<JsonElement>($"{Sessions}?page=2&pageSize=10");
        Assert.Empty(next.GetProperty("items").EnumerateArray());
        Assert.Equal(2L, next.GetProperty("totalCount").GetInt64());
        foreach (var query in new[] { "pageSize=999", "page=-1", "sortBy=token", "sortDirection=down", "page=1&page=2" })
            Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.GetAsync($"{Sessions}?{query}")).StatusCode);

        var targetId = target.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync($"{Sessions}/{targetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.DeleteAsync($"{Sessions}/{targetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync(Sessions)).StatusCode);
        var remaining = await h.Client.GetFromJsonAsync<JsonElement>(Sessions);
        Assert.True(Assert.Single(remaining.GetProperty("items").EnumerateArray()).GetProperty("isCurrent").GetBoolean());
        await using var audit = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events WHERE actor_id=@actor AND target_id=@target AND action='session.revoked'
            """);
        audit.Parameters.AddWithValue("actor", h.AdminId);
        audit.Parameters.AddWithValue("target", targetId);
        Assert.Equal(1L, (long)(await audit.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Only_administrators_can_inspect_and_terminate_other_human_sessions()
    {
        await using var h = await IdentityHarness.CreateAsync();
        const string password = "User login for session test";
        var role = await Create(h, "roles", new { name = "Session reader", permissions = new[] { "registry.read" } });
        var roleId = role.GetProperty("id").GetGuid();
        var user = await Create(h, "users", new { username = "reader", displayName = "Reader", roleId, password });
        var userId = user.GetProperty("id").GetGuid();
        using var first = await SignIn(h, "reader", password);
        using var second = await SignIn(h, "reader", password);
        var own = await first.GetFromJsonAsync<JsonElement>(Sessions);
        Assert.Equal(2L, own.GetProperty("totalCount").GetInt64());
        var adminPage = await h.Client.GetFromJsonAsync<JsonElement>(Sessions);
        var adminSession = Assert.Single(adminPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync($"{Sessions}?userId={h.AdminId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await first.DeleteAsync($"{Sessions}/{adminSession}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.DeleteAsync($"{Root}/users/{h.AdminId}/sessions")).StatusCode);
        var targetPage = await h.Client.GetFromJsonAsync<JsonElement>($"{Sessions}?userId={userId}");
        Assert.Equal(2L, targetPage.GetProperty("totalCount").GetInt64());
        var target = targetPage.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync($"{Sessions}/{target}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync($"{Root}/users/{userId}/sessions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync(Sessions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(Sessions)).StatusCode);
        var after = await h.Client.GetFromJsonAsync<JsonElement>($"{Sessions}?userId={userId}");
        Assert.Equal(0L, after.GetProperty("totalCount").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync($"{Sessions}?userId={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.DeleteAsync($"{Root}/users/{Guid.NewGuid()}/sessions")).StatusCode);
        await using var audit = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events WHERE actor_id=@actor AND target_id=@target AND action='sessions.revoked'
            """);
        audit.Parameters.AddWithValue("actor", h.AdminId);
        audit.Parameters.AddWithValue("target", userId);
        Assert.Equal(1L, (long)(await audit.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Service_credentials_are_neither_callers_nor_targets_of_human_session_management()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await Create(h, "roles", new { name = "Observer", permissions = new[] { "registry.read" } });
        var service = await Create(h, "services", new
        {
            username = "reader.service", displayName = "Reader Service", roleId = role.GetProperty("id").GetGuid()
        });
        var id = service.GetProperty("id").GetGuid();
        using var client = new HttpClient { BaseAddress = h.Client.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", service.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Sessions)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"{Sessions}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync($"{Sessions}?userId={id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.DeleteAsync($"{Root}/users/{id}/sessions")).StatusCode);
        await using var find = h.Source.CreateCommand("SELECT id FROM identity_sessions WHERE account_id=@id");
        find.Parameters.AddWithValue("id", id);
        var sessionId = (Guid)(await find.ExecuteScalarAsync())!;
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.DeleteAsync($"{Sessions}/{sessionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/assets/")).StatusCode);
    }

    [Fact]
    public async Task Session_scope_applies_to_counts_single_revocation_and_bulk_revocation_even_when_actor_ids_match()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var foreignSession = Guid.NewGuid();
        var expired = Guid.NewGuid();
        await using (var seed = h.Source.CreateCommand("""
            INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES (@org,@work);
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name) VALUES (@org,@work,@actor,0,'Other');
            INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,updated_by,updated_at,version)
                VALUES (@org,@work,@role,'Reader',ARRAY['registry.read'],@actor,now(),@actor,now(),@role);
            INSERT INTO identity_accounts(organization_id,workspace_id,id,username,password_hash,password_salt,role_id,enabled,
                created_by,created_at,updated_by,updated_at,version)
                SELECT @org,@work,@actor,'other.admin',password_hash,password_salt,@role,true,@actor,now(),@actor,now(),@role
                FROM identity_accounts WHERE username='admin';
            INSERT INTO identity_sessions(id,organization_id,workspace_id,account_id,token_hash,issued_at,expires_at)
                VALUES (@foreign,@org,@work,@actor,sha256(uuid_send(@foreign)),now(),now()+interval '1 hour'),
                    (@expired,@org,@local,@actor,sha256(uuid_send(@expired)),now()-interval '2 hours',now()-interval '1 hour');
            """))
        {
            seed.Parameters.AddWithValue("org", h.Scope.OrganizationId);
            seed.Parameters.AddWithValue("work", Guid.NewGuid());
            seed.Parameters.AddWithValue("local", h.Scope.WorkspaceId);
            seed.Parameters.AddWithValue("actor", h.AdminId);
            seed.Parameters.AddWithValue("role", Guid.NewGuid());
            seed.Parameters.AddWithValue("foreign", foreignSession);
            seed.Parameters.AddWithValue("expired", expired);
            await seed.ExecuteNonQueryAsync();
        }

        var page = await h.Client.GetFromJsonAsync<JsonElement>(Sessions);
        Assert.Equal(1L, page.GetProperty("unfilteredCount").GetInt64());
        Assert.True(Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("isCurrent").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.DeleteAsync($"{Sessions}/{foreignSession}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.DeleteAsync($"{Sessions}/{expired}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync($"{Root}/users/{h.AdminId}/sessions")).StatusCode);
        await using var check = h.Source.CreateCommand("SELECT count(*) FROM identity_sessions WHERE revoked_at IS NULL AND id IN (@expired,@foreign)");
        check.Parameters.AddWithValue("foreign", foreignSession);
        check.Parameters.AddWithValue("expired", expired);
        Assert.Equal(2L, (long)(await check.ExecuteScalarAsync())!);
    }

    private static async Task<JsonElement> Create(IdentityHarness h, string resource, object body)
    {
        using var response = await h.Client.PostAsJsonAsync($"{Root}/{resource}", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpClient> SignIn(IdentityHarness h, string username, string password)
    {
        using var response = await h.Anonymous.PostAsJsonAsync($"{Root}/login", new { username, password });
        var session = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        var client = new HttpClient { BaseAddress = h.Client.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        return client;
    }
}
