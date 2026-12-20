using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Robotics.Tests;

public sealed class ServiceAccountTests
{
    private const string Root = "/api/v1/identity";

    [Fact]
    public async Task Service_grants_are_scoped_and_rotating_or_disabling_revokes_old_credentials()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await h.Client.PostAsJsonAsync($"{Root}/roles",
            new { name = "Asset reporting", permissions = new[] { "registry.read" } });
        Assert.Equal(HttpStatusCode.Created, role.StatusCode);
        var roleData = await role.Content.ReadFromJsonAsync<JsonElement>();
        var roleId = roleData.GetProperty("id").GetGuid();
        var request = new { username = "reporting.service", displayName = "Reporting", roleId };
        var created = await h.Client.PostAsJsonAsync($"{Root}/services", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        var grant = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = grant.GetProperty("id").GetGuid();
        var version = grant.GetProperty("version").GetGuid();
        var firstToken = grant.GetProperty("token").GetString()!;
        await using (var stored = h.Source.CreateCommand("""
            SELECT expires_at-issued_at, expires_at, encode(token_hash,'hex'), password_hash, password_salt
            FROM identity_sessions s JOIN identity_accounts a
            ON (a.organization_id,a.workspace_id,a.id)=(s.organization_id,s.workspace_id,s.account_id)
            WHERE a.id=@id
            """))
        {
            stored.Parameters.AddWithValue("id", id);
            await using var row = await stored.ExecuteReaderAsync();
            Assert.True(await row.ReadAsync());
            Assert.InRange(row.GetFieldValue<TimeSpan>(0), TimeSpan.FromSeconds(1), TimeSpan.FromDays(30));
            var expiresAt = grant.GetProperty("expiresAt").GetDateTimeOffset();
            Assert.True((expiresAt - row.GetFieldValue<DateTimeOffset>(1)).Duration() < TimeSpan.FromMilliseconds(1));
            Assert.NotEqual(firstToken, row.GetString(2));
            Assert.True(row.IsDBNull(3) && row.IsDBNull(4));
            Assert.False(await row.ReadAsync());
        }
        var path = $"{Root}/services/{id}";
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PostAsJsonAsync($"{Root}/services", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync($"{Root}/users/{id}")).StatusCode);
        var escalation = await h.Client.PutAsJsonAsync($"{Root}/roles/{roleId}",
            new { name = "Asset reporting", permissions = new[] { "identity.manage" }, version = roleData.GetProperty("version").GetGuid() });
        Assert.Equal(HttpStatusCode.Conflict, escalation.StatusCode);
        var metadata = await h.Client.GetFromJsonAsync<JsonElement>(path);
        Assert.False(metadata.TryGetProperty("token", out _));
        Assert.Equal(h.AdminId, metadata.GetProperty("createdBy").GetGuid());
        var list = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/services?status=enabled");
        Assert.Equal(id, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        using var service = new HttpClient { BaseAddress = h.Client.BaseAddress };
        service.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstToken);
        Assert.Equal(HttpStatusCode.OK, (await service.GetAsync("/api/v1/assets/")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await service.PostAsJsonAsync($"{path}/rotate", new { version })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await service.GetAsync($"{Root}/services")).StatusCode);
        var login = await h.Anonymous.PostAsJsonAsync($"{Root}/login", new { request.username, password = firstToken });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);

        var rotations = await Task.WhenAll(
            h.Client.PostAsJsonAsync($"{path}/rotate", new { version }),
            h.Client.PostAsJsonAsync($"{path}/rotate", new { version }));
        Assert.Single(rotations, r => r.StatusCode == HttpStatusCode.Conflict);
        var rotated = Assert.Single(rotations, r => r.StatusCode == HttpStatusCode.OK);
        var replacement = await rotated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.Unauthorized, (await service.GetAsync("/api/v1/assets/")).StatusCode);
        var secondToken = replacement.GetProperty("token").GetString()!;
        Assert.NotEqual(firstToken, secondToken);
        service.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondToken);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.DeleteAsync($"{path}?version={version}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await service.GetAsync("/api/v1/assets/")).StatusCode);
        version = replacement.GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync($"{path}?version={version}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await service.GetAsync("/api/v1/assets/")).StatusCode);
        var disabled = await h.Client.GetFromJsonAsync<JsonElement>(path);
        Assert.False(disabled.GetProperty("enabled").GetBoolean());
        var again = await h.Client.PostAsJsonAsync($"{path}/rotate", new { version = disabled.GetProperty("version").GetGuid() });
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        await using var audit = h.Source.CreateCommand("""
            SELECT action FROM identity_events WHERE target_id=@id AND actor_id=@admin
            AND organization_id=@org AND workspace_id=@work AND action LIKE 'service.%' ORDER BY action
            """);
        audit.Parameters.AddWithValue("id", id);
        audit.Parameters.AddWithValue("admin", h.AdminId);
        audit.Parameters.AddWithValue("org", h.Scope.OrganizationId);
        audit.Parameters.AddWithValue("work", h.Scope.WorkspaceId);
        await using var events = await audit.ExecuteReaderAsync();
        var actions = new List<string>();
        while (await events.ReadAsync()) actions.Add(events.GetString(0));
        Assert.Equal(new[] { "service.created", "service.disabled", "service.rotated" }, actions);
    }

    [Fact]
    public async Task Service_operations_reject_administrator_roles_and_human_targets()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var request = new { username = "unsafe.service", displayName = "Reporting", roleId = h.AdminRoleId };
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.PostAsJsonAsync($"{Root}/services", request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync($"{Root}/services", request)).StatusCode);
        var foreignRole = Guid.NewGuid();
        await using (var provision = h.Source.CreateCommand("""
            INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES (@org,@work);
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name) VALUES (@org,@work,@actor,0,'Foreign admin');
            INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,updated_by,updated_at,version)
                VALUES (@org,@work,@role,'Foreign role',ARRAY['registry.read'],@actor,now(),@actor,now(),@version);
            """))
        {
            provision.Parameters.AddWithValue("org", h.Scope.OrganizationId);
            provision.Parameters.AddWithValue("work", Guid.NewGuid());
            provision.Parameters.AddWithValue("actor", Guid.NewGuid());
            provision.Parameters.AddWithValue("role", foreignRole);
            provision.Parameters.AddWithValue("version", Guid.NewGuid());
            await provision.ExecuteNonQueryAsync();
        }
        var outside = await h.Client.PostAsJsonAsync($"{Root}/services",
            new { request.username, request.displayName, roleId = foreignRole });
        Assert.Equal(HttpStatusCode.NotFound, outside.StatusCode);
        var admin = $"{Root}/services/{h.AdminId}";
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync($"{admin}/rotate", new { version = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.DeleteAsync($"{admin}?version={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync($"{Root}/me")).StatusCode);
        var list = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/services");
        Assert.Empty(list.GetProperty("items").EnumerateArray());
    }
}
