using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT30InvitationTests
{
    private const string Identity = "/api/v1/identity";
    private const string Invitations = Identity + "/invitations";
    private const string Password = "Fixture-only new account 760";

    private static async Task<T> Create<T>(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<SavedIdentity> Role(IdentityHarness h, string name, params string[] permissions) =>
        Create<SavedIdentity>(h.Client, Identity + "/roles", new { name, permissions });

    private static Task<IssuedInvitation> Invite(HttpClient client, Guid roleId, string username) =>
        Create<IssuedInvitation>(client, Invitations, new { username, displayName = "New Member", roleId });

    private static Task<HttpResponseMessage> Accept(IdentityHarness h, IssuedInvitation invitation) =>
        h.Anonymous.PostAsJsonAsync(Invitations + "/accept", new { invitation.Token, password = Password });

    [Fact]
    public async Task Issue_is_scoped_and_one_use_and_accepted_account_has_only_selected_role()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await Role(h, "Readers", Permissions.RegistryRead);
        var invitation = await Invite(h.Client, role.Id, "member");
        Assert.Equal(64, invitation.Token.Length);
        Assert.DoesNotContain(invitation.Token, invitation.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Invitations)).StatusCode);
        Assert.DoesNotContain(invitation.Token, await h.Client.GetStringAsync(Invitations));
        await using var stored = h.Source.CreateCommand("SELECT octet_length(token_hash) FROM identity_invitations");
        Assert.Equal(32, await stored.ExecuteScalarAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Anonymous.PostAsJsonAsync(Invitations + "/accept",
            new { invitation.Token, password = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Accept(h, invitation)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(h, invitation)).StatusCode);
        var row = Assert.Single((await h.Client.GetFromJsonAsync<PageResult<InvitationEntry>>(
            Invitations + "?status=accepted&search=MEM&sortBy=expiresAt&createdBy=" + h.AdminId))!.Items);
        Assert.Equal(invitation.Id, row.Id);
        Assert.Equal("accepted", row.Status);
        Assert.NotEqual(invitation.Version, row.Version);
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var login = await identity.SignInAsync("member", Password);
        var actor = await identity.AuthenticateAsync(login!.Token);
        Assert.Equal(h.Scope, actor!.Scope);
        Assert.Equal([Permissions.RegistryRead], actor.Permissions);
    }

    [Fact]
    public async Task Only_one_of_two_pending_invitations_or_direct_creation_can_consume_last_seat()
    {
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        await using var h = await IdentityHarness.CreateScopedAsync(scope, false, "--Seats:DefaultLimit=10",
            $"--Seats:Mappings:0:OrganizationId={scope.OrganizationId}",
            $"--Seats:Mappings:0:WorkspaceId={scope.WorkspaceId}", "--Seats:Mappings:0:Limit=2");
        var role = await Role(h, "Readers", Permissions.RegistryRead);
        var first = await Invite(h.Client, role.Id, "first");
        var second = await Invite(h.Client, role.Id, "second");
        var create = new { username = "third", displayName = "Other", roleId = role.Id, password = Password };
        var attempts = await Task.WhenAll(Accept(h, first), Accept(h, second),
            h.Client.PostAsJsonAsync(Identity + "/users", create));
        Assert.Single(attempts, x => x.IsSuccessStatusCode);
        Assert.Equal(2, attempts.Count(x => x.StatusCode == HttpStatusCode.Conflict));
        var options = await h.Client.GetFromJsonAsync<InvitationOptions>(Invitations + "/options");
        Assert.Equal(2, options!.Used);
        Assert.Equal(2, options.Limit);
        Assert.Equal("local", options.Source);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PostAsJsonAsync(Invitations,
            new { username = "fourth", displayName = "No seat", roleId = role.Id })).StatusCode);
    }

    private static async Task<HttpClient> SignIn(IdentityHarness h, string username)
    {
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        var login = await identity.SignInAsync(username, Password);
        var client = new HttpClient { BaseAddress = h.Client.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        return client;
    }

    [Fact]
    public async Task Delegated_manager_cannot_extend_permissions_or_manage_other_invitations()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var read = await Role(h, "Readers", Permissions.RegistryRead);
        var delegateRole = await Role(h, "Delegate", Permissions.InvitationManage);
        var assignment = await Create<SavedIdentity>(h.Client, Identity + "/users",
            new CreateUser("manager", "Inviter", Password, delegateRole.Id, [read.Id]));
        using var manager = await SignIn(h, "manager");
        var options = await manager.GetFromJsonAsync<InvitationOptions>(Invitations + "/options?pageSize=10&search=read");
        Assert.Equal(read.Id, Assert.Single(options!.Items).Id);
        Assert.Equal(1, options.UnfilteredCount);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(Identity + "/users")).StatusCode);
        foreach (var roleId in new[] { h.AdminRoleId, delegateRole.Id })
            Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync(Invitations,
                new CreateInvitation("escalation", "Broader grants", roleId))).StatusCode);
        var own = await Invite(manager, read.Id, "managed");
        var other = await Invite(h.Client, read.Id, "admin-invited");
        var items = await manager.GetFromJsonAsync<PageResult<InvitationEntry>>(Invitations);
        Assert.Equal(own.Id, Assert.Single(items!.Items).Id);
        Assert.Equal(1, items.UnfilteredCount);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(
            $"{Invitations}/{other.Id}/revoke", new RevokeInvitation(other.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(
            $"{Invitations}/{own.Id}/revoke", new RevokeInvitation(Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync(
            $"{Invitations}/{own.Id}/revoke", new RevokeInvitation(own.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(h, own)).StatusCode);
        var stale = await Invite(manager, read.Id, "before-demotion");
        var demotion = new EditUser("Inviter", delegateRole.Id, true, assignment.Version, []);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.PutAsJsonAsync($"{Identity}/users/{assignment.Id}", demotion)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(h, stale)).StatusCode);
    }

    [Fact]
    public async Task No_cross_workspace_visibility_or_grants_and_token_fixes_the_target_workspace()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var scope = new RecordScope(h.Scope.OrganizationId, Guid.NewGuid());
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        await identity.ProvisionAsync(scope, "Organization", "Additional Workspace", "other-admin", "Admin", Password);
        using var second = await SignIn(h, "other-admin");
        var read = await Role(h, "Readers", Permissions.RegistryRead);
        var issued = await Invite(h.Client, read.Id, "original");
        Assert.Empty((await second.GetFromJsonAsync<PageResult<InvitationEntry>>(Invitations))!.Items);
        Assert.Equal(HttpStatusCode.Forbidden, (await second.PostAsJsonAsync(Invitations,
            new CreateInvitation("foreigner", "Other workspace", read.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await second.PostAsJsonAsync(
            $"{Invitations}/{issued.Id}/revoke", new RevokeInvitation(issued.Version))).StatusCode);
        var accept = new { issued.Token, password = Password, scope, username = "other-admin", roleId = h.AdminRoleId };
        Assert.Equal(HttpStatusCode.NoContent, (await second.PostAsJsonAsync(Invitations + "/accept", accept)).StatusCode);
        var login = await identity.SignInAsync("original", Password);
        var user = await identity.AuthenticateAsync(login!.Token);
        Assert.Equal(h.Scope, user!.Scope);
        Assert.Equal([Permissions.RegistryRead], user.Permissions);
    }

    [Fact]
    public async Task Expired_changed_or_used_invitations_cannot_create_or_overwrite_an_account()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await Role(h, "Readers", Permissions.RegistryRead);
        var expired = await Invite(h.Client, role.Id, "expired");
        await using (var expire = h.Source.CreateCommand("""
            UPDATE identity_invitations SET created_at=now()-interval '3 days', expires_at=now()-interval '1 day'
            WHERE id=@id
            """))
        {
            expire.Parameters.AddWithValue("id", expired.Id);
            await expire.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(h, expired)).StatusCode);
        var stale = await Invite(h.Client, role.Id, "changed");
        var grants = new EditRole("Changed", [Permissions.RegistryRead, Permissions.KinematicsUse], role.Version);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.PutAsJsonAsync($"{Identity}/roles/{role.Id}", grants)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(h, stale)).StatusCode);
        var collision = await Invite(h.Client, role.Id, "collision");
        await Create<SavedIdentity>(h.Client, Identity + "/users",
            new CreateUser("collision", "Existing account", IdentityHarness.AdminPassword, role.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await Accept(h, collision)).StatusCode);
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        Assert.Null(await identity.SignInAsync("collision", Password));
        Assert.NotNull(await identity.SignInAsync("collision", IdentityHarness.AdminPassword));
        var one = await Invite(h.Client, role.Id, "single-use");
        var results = await Task.WhenAll(Accept(h, one), Accept(h, one));
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Disabling_releases_a_seat_and_reenabling_checks_again_while_services_never_consume_seats()
    {
        await using var h = await IdentityHarness.CreateAsync(false, "--Seats:DefaultLimit=2");
        var role = await Role(h, "Readers", Permissions.RegistryRead);
        var user = await Create<SavedIdentity>(h.Client, Identity + "/users",
            new CreateUser("existing", "Existing", Password, role.Id));
        var path = $"{Identity}/users/{user.Id}";
        var disable = new EditUser("Existing", role.Id, false, user.Version);
        var disabled = await h.Client.PutAsJsonAsync(path, disable);
        var update = await disabled.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>();
        var invite = await Invite(h.Client, role.Id, "replacement");
        Assert.Equal(HttpStatusCode.NoContent, (await Accept(h, invite)).StatusCode);
        var enable = new EditUser("Existing", role.Id, true, update!.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync(path, enable)).StatusCode);
        var service = new { username = "asset.service", displayName = "Service", roleId = role.Id };
        Assert.Equal(HttpStatusCode.Created, (await h.Client.PostAsJsonAsync(Identity + "/services", service)).StatusCode);
        Assert.Equal(2, (await h.Client.GetFromJsonAsync<InvitationOptions>(Invitations + "/options"))!.Used);
    }
}
