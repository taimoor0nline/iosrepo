using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT27WorkspaceAccessTests
{
    private const string Path = "/api/v1/identity/workspaces";
    private const string OtherPassword = "Fixture only: other local password 912";
    private static readonly object Credentials = new
    {
        currentPassword = IdentityHarness.AdminPassword, username = "other", password = OtherPassword
    };

    [Fact]
    public async Task Directional_link_rotates_tokens_preserves_expiry_and_does_not_delegate_the_home_account()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var other = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        await identity.ProvisionAsync(other, "Other company", "Plant", "other", "Other admin", OtherPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync(Path + "/link",
            new {currentPassword = "wrong", username = "other", password = OtherPassword})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync(Path + "/link",
            new {currentPassword = IdentityHarness.AdminPassword, username = "other", password = "wrong"})).StatusCode);
        Assert.Single((await List(h.Client)).Items);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.PostAsJsonAsync(Path + "/link", Credentials)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PostAsJsonAsync(Path + "/link", Credentials)).StatusCode);
        var menu = await List(h.Client);
        Assert.True(menu.CanLink);
        var home = Assert.Single(menu.Items, x => x.Home);
        Assert.True(home.Current);
        var target = Assert.Single(menu.Items, x => !x.Home);
        Assert.Equal("Other company", target.OrganizationName);
        Assert.Equal("Plant", target.WorkspaceName);
        Assert.NotEqual(other.WorkspaceId, target.Id);

        using var independent = As(h, (await identity.SignInAsync("other", OtherPassword))!);
        Assert.Single((await List(independent)).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await Switch(independent, home.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await independent.DeleteAsync($"{Path}/{target.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Switch(h.Client, other.WorkspaceId)).StatusCode);
        var awaySession = await Enter(h.Client, target.Id);
        using var away = As(h, awaySession);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Client.GetAsync(Path)).StatusCode);
        var me = await away.GetFromJsonAsync<JsonElement>("/api/v1/identity/me");
        Assert.Equal(other.OrganizationId, me.GetProperty("organizationId").GetGuid());
        Assert.Equal(other.WorkspaceId, me.GetProperty("workspaceId").GetGuid());
        var switched = await List(away);
        Assert.False(switched.CanLink);
        Assert.Equal(target.Id, Assert.Single(switched.Items, x => x.Current).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await away.PostAsJsonAsync(Path + "/link", Credentials)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await away.DeleteAsync($"{Path}/{target.Id}")).StatusCode);
        var backSession = await Enter(away, home.Id);
        Assert.Equal(awaySession.ExpiresAt, backSession.ExpiresAt);
        Assert.NotEqual(awaySession.Token, backSession.Token);
        using var back = As(h, backSession);
        Assert.Equal(HttpStatusCode.Unauthorized, (await away.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Client.GetAsync(Path)).StatusCode);
        Assert.True(Assert.Single((await List(back)).Items, x => x.Current).Home);
        Assert.Equal(HttpStatusCode.NoContent, (await back.DeleteAsync($"{Path}/{target.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Switch(back, target.Id)).StatusCode);
        Assert.Single((await List(back)).Items);
    }

    [Fact]
    public async Task Unlink_home_revocation_and_password_resets_invalidate_away_sessions()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var other = new RecordScope(h.Scope.OrganizationId, Guid.NewGuid());
        await identity.ProvisionAsync(other, "Same company", "Plant", "other", "Other admin", OtherPassword);
        using var manager = As(h, (await identity.SignInAsync("admin", IdentityHarness.AdminPassword))!);
        var original = (await identity.AuthenticateAsync(h.Client.DefaultRequestHeaders.Authorization!.Parameter))!;
        (await h.Client.PostAsJsonAsync(Path + "/link", Credentials)).EnsureSuccessStatusCode();
        var id = Assert.Single((await List(h.Client)).Items, x => !x.Home).Id;
        using var first = As(h, await Enter(h.Client, id));
        await identity.RevokeAsync(original);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync(Path)).StatusCode);
        using var direct = As(h, (await identity.SignInAsync("admin", IdentityHarness.AdminPassword))!);
        using var second = As(h, await Enter(direct, id));
        (await manager.DeleteAsync($"{Path}/{id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(Path)).StatusCode);
        (await manager.PostAsJsonAsync(Path + "/link", Credentials)).EnsureSuccessStatusCode();
        var renewed = Assert.Single((await List(manager)).Items, x => !x.Home).Id;
        Assert.NotEqual(id, renewed);
        using var third = As(h, await Enter(manager, renewed));
        var recovery = new PostgresPasswordRecovery(h.Source, TimeProvider.System);
        var grant = await recovery.IssueOfflineAsync(h.Scope, "admin");
        const string replacement = "Replacement fixture only 137";
        await recovery.ResetAsync(new ResetPasswordRequest(grant.Token, replacement));
        Assert.Equal(HttpStatusCode.Unauthorized, (await third.GetAsync(Path)).StatusCode);
        using var reset = As(h, (await identity.SignInAsync("admin", replacement))!);
        Assert.Single((await List(reset)).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await Switch(reset, renewed)).StatusCode);
    }

    [Fact]
    public async Task Federated_sessions_cannot_use_or_add_local_links_and_target_lockout_is_enforced()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var other = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        await identity.ProvisionAsync(other, "Other company", "Plant", "other", "Other admin", OtherPassword);
        (await h.Client.PostAsJsonAsync(Path + "/link", Credentials)).EnsureSuccessStatusCode();
        var id = Assert.Single((await List(h.Client)).Items, x => !x.Home).Id;
        await using var locked = h.Source.CreateCommand("""
            UPDATE identity_accounts SET locked_until=now()+interval '10 minutes' WHERE username='other'
            """);
        await locked.ExecuteNonQueryAsync();
        Assert.Single((await List(h.Client)).Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await Switch(h.Client, id)).StatusCode);
        await using var federated = h.Source.CreateCommand("""
            UPDATE identity_roles SET permissions=ARRAY['registry.read'] WHERE organization_id=@org;
            UPDATE identity_sessions SET federated=true WHERE organization_id=@org
            """);
        federated.Parameters.AddWithValue("org", h.Scope.OrganizationId);
        await federated.ExecuteNonQueryAsync();
        var menu = await List(h.Client);
        Assert.False(menu.CanLink);
        Assert.Empty(menu.Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await Switch(h.Client, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Client.PostAsJsonAsync(Path + "/link", Credentials)).StatusCode);
    }

    [Fact]
    public async Task Disabled_target_stays_unlinked_after_reactivation_and_cannot_disclose_metadata()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var other = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        await identity.ProvisionAsync(other, "Other company", "Plant", "other", "Other admin", OtherPassword);
        using var manager = As(h, (await identity.SignInAsync("admin", IdentityHarness.AdminPassword))!);
        (await h.Client.PostAsJsonAsync(Path + "/link", Credentials)).EnsureSuccessStatusCode();
        var id = Assert.Single((await List(h.Client)).Items, x => !x.Home).Id;
        using var switched = As(h, await Enter(h.Client, id));
        await using var deactivate = h.Source.CreateCommand("UPDATE identity_accounts SET enabled=false WHERE username='other'");
        await deactivate.ExecuteNonQueryAsync();
        Assert.Single((await List(manager)).Items);
        Assert.Equal(HttpStatusCode.Unauthorized, (await switched.GetAsync(Path)).StatusCode);
        await using var reactivate = h.Source.CreateCommand("UPDATE identity_accounts SET enabled=true WHERE username='other'");
        await reactivate.ExecuteNonQueryAsync();
        Assert.Single((await List(manager)).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await Switch(manager, id)).StatusCode);
    }

    [Fact]
    public async Task Moving_between_targets_cannot_chain_links_and_logout_ends_both_sessions()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var other = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var last = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        await identity.ProvisionAsync(other, "Other company", "Plant", "other", "Other admin", OtherPassword);
        await identity.ProvisionAsync(last, "Last company", "Warehouse", "last", "Last admin", OtherPassword);
        var original = (await identity.AuthenticateAsync(h.Client.DefaultRequestHeaders.Authorization!.Parameter))!;
        (await h.Client.PostAsJsonAsync(Path + "/link", Credentials)).EnsureSuccessStatusCode();
        var credentials = new {currentPassword = IdentityHarness.AdminPassword, username = "last", password = OtherPassword};
        (await h.Client.PostAsJsonAsync(Path + "/link", credentials)).EnsureSuccessStatusCode();
        var menu = await List(h.Client);
        var otherId = Assert.Single(menu.Items, x => x.Username=="other").Id;
        var lastId = Assert.Single(menu.Items, x => x.Username=="last").Id;
        using var independent = As(h, (await identity.SignInAsync("other", OtherPassword))!);
        (await independent.PostAsJsonAsync(Path + "/link",
            new {currentPassword = OtherPassword, username = "last", password = OtherPassword})).EnsureSuccessStatusCode();
        var foreignLink = Assert.Single((await List(independent)).Items, x => !x.Home).Id;
        (await independent.PostAsync("/api/v1/identity/logout", null)).EnsureSuccessStatusCode();

        using var first = As(h, await Enter(h.Client, otherId));
        Assert.Equal(HttpStatusCode.NotFound, (await Switch(first, foreignLink)).StatusCode);
        var recovery = new PostgresPasswordRecovery(h.Source, TimeProvider.System);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => recovery.IssueAsync(original, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound,
            (await first.PostAsync($"/api/v1/identity/users/{h.AdminId}/recovery", null)).StatusCode);
        using var second = As(h, await Enter(first, lastId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync(Path)).StatusCode);
        Assert.Equal(lastId, Assert.Single((await List(second)).Items, x => x.Current).Id);
        (await second.PostAsync("/api/v1/identity/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(Path)).StatusCode);
        await using var count = h.Source.CreateCommand("SELECT count(*) FROM identity_sessions WHERE revoked_at IS NULL");
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Concurrent_switch_issues_once_and_enforces_destination_roles_and_site_restrictions()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var other = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        await identity.ProvisionAsync(other, "Other company", "Plant", "other", "Other admin", OtherPassword);
        using var admin = As(h, (await identity.SignInAsync("other", OtherPassword))!);
        var role = (await (await admin.PostAsJsonAsync("/api/v1/identity/roles",
            new CreateRole("Reader", [Permissions.RegistryRead]))).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<SavedIdentity>())!;
        var reader = (await (await admin.PostAsJsonAsync("/api/v1/identity/users",
            new CreateUser("reader", "Reader", OtherPassword, role.Id))).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<SavedIdentity>())!;
        var credentials = new {currentPassword = IdentityHarness.AdminPassword, username = "reader", password = OtherPassword};
        (await h.Client.PostAsJsonAsync(Path + "/link", credentials)).EnsureSuccessStatusCode();
        var id = Assert.Single((await List(h.Client)).Items, x => !x.Home).Id;

        var attempts = await Task.WhenAll(Switch(h.Client, id), Switch(h.Client, id));
        var success = Assert.Single(attempts, x => x.IsSuccessStatusCode);
        Assert.Single(attempts, x => x.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
        using var switched = As(h, (await success.Content.ReadFromJsonAsync<IssuedSession>())!);
        var me = await switched.GetFromJsonAsync<JsonElement>("/api/v1/identity/me");
        Assert.Equal(Permissions.RegistryRead, Assert.Single(me.GetProperty("permissions").EnumerateArray()).GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await switched.GetAsync("/api/v1/identity/users")).StatusCode);
        (await admin.PostAsJsonAsync("/api/v1/workspace/partner-accounts",
            new {accountId = reader.Id, internalAccount = true})).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await switched.GetAsync(Path)).StatusCode);
        using var owner = As(h, (await identity.SignInAsync("admin", IdentityHarness.AdminPassword))!);
        Assert.Single((await List(owner)).Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(Path + "/link", credentials)).StatusCode);
        using var restricted = As(h, (await identity.SignInAsync("reader", OtherPassword))!);
        Assert.Empty((await List(restricted)).Items);
    }

    private static async Task<WorkspaceAccessList> List(HttpClient client) =>
        (await client.GetFromJsonAsync<WorkspaceAccessList>(Path))!;
    private static Task<HttpResponseMessage> Switch(HttpClient client, Guid id) =>
        client.PostAsJsonAsync(Path + "/switch", new {id});
    private static async Task<IssuedSession> Enter(HttpClient client, Guid id)
    {
        using var response = await Switch(client, id);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
    }

    private static HttpClient As(IdentityHarness h, IssuedSession session) => new()
    {
        BaseAddress = h.Client.BaseAddress,
        DefaultRequestHeaders = {Authorization = new AuthenticationHeaderValue("Bearer", session.Token)}
    };
}
