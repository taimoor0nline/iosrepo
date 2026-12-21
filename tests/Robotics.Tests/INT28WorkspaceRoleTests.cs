using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using Robotics.Application.Email;
using Robotics.Infrastructure.Email;
using Robotics.Infrastructure.Identity;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT28WorkspaceRoleTests
{
    private const string Root = "/api/v1/identity";
    private const string Password = "Fixture-only account password 288";
    private static async Task<JsonElement> Role(IdentityHarness h, string name, params string[] permissions) =>
        await Read(await h.Client.PostAsJsonAsync($"{Root}/roles", new { name, permissions }));

    private static async Task SignIn(IdentityHarness h)
    {
        var result = await Read(await h.Anonymous.PostAsJsonAsync($"{Root}/login", new { username = "designer", password = Password }));
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.GetProperty("token").GetString());
    }

    [Fact]
    public async Task Supplemental_grants_allow_engineering_writes_without_identity_or_advisory_management()
    {
        await using var f = await Fixture.CreateAsync();
        var h = f.H;
        var assetId = await f.Asset(await f.Site("SITE28"), "PUMP28");
        var roleId = (await Role(h, "Readers", "registry.read")).GetProperty("id").GetGuid();
        var engineer = await Role(h, "Designers", "engineering.manage", "registry.read");
        var supplemental = engineer.GetProperty("id").GetGuid();
        var user = await Read(await h.Client.PostAsJsonAsync($"{Root}/users", new {
            username = "designer", displayName = "Designer", password = Password, roleId, additionalRoleIds = new[] { supplemental } }));
        var path = $"{Root}/users/{user.GetProperty("id")}";
        var account = await h.Client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(supplemental, Assert.Single(account.GetProperty("additionalRoleIds").EnumerateArray()).GetGuid());
        Assert.Equal("Designers", Assert.Single(account.GetProperty("additionalRoleNames").EnumerateArray()).GetString());
        var filtered = await h.Client.GetFromJsonAsync<JsonElement>($"{Root}/users?search=designers");
        Assert.Equal(1L, filtered.GetProperty("totalCount").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.DeleteAsync(
            $"{Root}/roles/{supplemental}?version={engineer.GetProperty("version")}")).StatusCode);
        await SignIn(h);
        var me = await h.Anonymous.GetFromJsonAsync<JsonElement>($"{Root}/me");
        Assert.Equal(new[] { "engineering.manage", "registry.read" },
            me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Order(StringComparer.Ordinal));
        var draft = new { assetId, revision = 1, name = "Fixture", manufacturer = "Fixture Maker", model = "P01", documentReference = "SOP-001" };
        Assert.Equal(HttpStatusCode.Created, (await h.Anonymous.PostAsJsonAsync("/api/v1/equipment-profiles", draft)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.PostAsJsonAsync("/api/v1/advisories/rules", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.PostAsJsonAsync($"{Root}/roles",
            new { name = "Escalation", permissions = new[] { "identity.manage" } })).StatusCode);
        await Read(await h.Client.PutAsJsonAsync($"{Root}/roles/{supplemental}", new {
            name = "Designers", permissions = new[] { "engineering.manage", "advisory.manage" }, version = engineer.GetProperty("version") }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync($"{Root}/me")).StatusCode);
        await SignIn(h);
        var change = new { displayName = "Designer", enabled = true, roleId, version = account.GetProperty("version"), additionalRoleIds = Array.Empty<Guid>() };
        await Read(await h.Client.PutAsJsonAsync(path, change));
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync($"{Root}/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync(path, change)).StatusCode);
        await SignIn(h);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.PostAsJsonAsync("/api/v1/equipment-profiles", draft)).StatusCode);
    }

    [Fact]
    public async Task Delegated_advisory_manager_sees_approved_choices_without_channel_configuration()
    {
        await using var f = await Fixture.CreateAsync();
        var h = f.H;
        var site = await f.Site("ADVISORY28");
        var asset = await f.Asset(site, "VESSEL28");
        var gateway = await f.Gateway(site, "GW28");
        var channel = await Read(await h.Client.PostAsJsonAsync(Channels, Mapping(asset, gateway.Id)));
        var channelId = channel.GetProperty("id").GetGuid();
        var role = await Role(h, "Advisory managers", "registry.read", "advisory.manage");
        await Read(await h.Client.PostAsJsonAsync($"{Root}/users", new {
            username = "designer", displayName = "Designer", password = Password, roleId = role.GetProperty("id") }));
        await SignIn(h);
        const string lookup = "/api/v1/advisories/approved-channels?status=draft";
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.GetAsync(Channels)).StatusCode);
        var draft = await Read(await h.Anonymous.GetAsync(lookup));
        Assert.Empty(draft.GetProperty("items").EnumerateArray());
        Assert.Equal(0, draft.GetProperty("unfilteredCount").GetInt64());
        await Read(await h.Client.PostAsJsonAsync($"{Channels}/{channelId}/approve", new {
            version = channel.GetProperty("version"), approvalReference = "LAB-28" }));
        var approved = await Read(await h.Anonymous.GetAsync(lookup));
        var choice = Assert.Single(approved.GetProperty("items").EnumerateArray());
        Assert.Equal(channelId, choice.GetProperty("id").GetGuid());
        Assert.False(choice.TryGetProperty("sourceRef", out _));
        Assert.False(choice.TryGetProperty("gatewayId", out _));
        await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/advisories/rules", new {
            channelId, name = "High temperature", direction = "above", threshold = 80, severity = "warning" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.PostAsJsonAsync("/api/v1/equipment-profiles", new { })).StatusCode);
    }

    [Fact]
    public async Task Supplemental_admin_cannot_use_public_recovery_and_remains_eligible_for_operator_recovery()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var roleId = (await Role(h, "Readers", "registry.read")).GetProperty("id").GetGuid();
        var user = await Read(await h.Client.PostAsJsonAsync($"{Root}/users", new {
            username = "designer", displayName = "Designer", password = Password, roleId, additionalRoleIds = new[] { h.AdminRoleId } }));
        (await h.Client.PutAsJsonAsync($"/api/v1/email/recipients/{user.GetProperty("id")}",
            new SetRecipient("designer@example.invalid", true, user.GetProperty("version").GetGuid()))).EnsureSuccessStatusCode();

        var settings = new SmtpSettings { Enabled = true, SelfServiceRecoveryEnabled = true, Host = "127.0.0.1",
            Sender = "sender@example.invalid", EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };
        var publicReset = new PostgresSelfServiceRecovery(h.Source,
            new EmailOutboxWriter(settings, new EmailPayloadProtection(settings)), TimeProvider.System);
        await publicReset.RequestAsync("designer", default);
        await using var count = h.Source.CreateCommand("SELECT count(*) FROM email_outbox");
        Assert.Equal(0L, await count.ExecuteScalarAsync());
        var recovery = new PostgresPasswordRecovery(h.Source, TimeProvider.System);
        var issued = await recovery.IssueOfflineAsync(h.Scope, "designer");
        Assert.False(string.IsNullOrEmpty(issued.Token));
    }

    [Fact]
    public async Task Last_administrator_can_be_supplemental_and_survives_role_removal()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var roleId = (await Role(h, "Readers", "registry.read")).GetProperty("id").GetGuid();
        var path = $"{Root}/users/{h.AdminId}";
        var admin = await h.Client.GetFromJsonAsync<JsonElement>(path);
        var updated = await Read(await h.Client.PutAsJsonAsync(path, new { displayName = "Admin", roleId, enabled = true,
            additionalRoleIds = new[] { h.AdminRoleId }, version = admin.GetProperty("version") }));
        var login = await Read(await h.Client.PostAsJsonAsync($"{Root}/login", new { username = "admin", password = IdentityHarness.AdminPassword }));
        h.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
        var change = new { displayName = "Admin", roleId, enabled = true, additionalRoleIds = Array.Empty<Guid>(), version = updated.GetProperty("version") };
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync(path, change)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Supplemental_roles_reject_duplicates_and_foreign_workspace_and_service_escalation()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var role = await Role(h, "Read only", "registry.read");
        var roleId = role.GetProperty("id").GetGuid();
        var foreign = Guid.NewGuid();
        await using (var provision = h.Source.CreateCommand("""
            INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES(@org,@work);
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name) VALUES(@org,@work,@actor,0,'Foreign');
            INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,updated_by,updated_at,version)
            VALUES(@org,@work,@role,'Foreign',ARRAY['identity.manage'],@actor,now(),@actor,now(),gen_random_uuid());
            """))
        {
            provision.Parameters.AddWithValue("org", h.Scope.OrganizationId);
            provision.Parameters.AddWithValue("work", Guid.NewGuid());
            provision.Parameters.AddWithValue("actor", Guid.NewGuid());
            provision.Parameters.AddWithValue("role", foreign);
            await provision.ExecuteNonQueryAsync();
        }
        object User(params Guid[] additionalRoleIds) => new { username = "designer", displayName = "Designer", password = Password, roleId, additionalRoleIds };
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync($"{Root}/users", User(roleId))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync($"{Root}/users", User(h.AdminRoleId, h.AdminRoleId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync($"{Root}/users", User(foreign))).StatusCode);
        await Read(await h.Client.PostAsJsonAsync($"{Root}/services", new { username = "reporter", displayName = "Reporter", roleId }));
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync($"{Root}/roles/{roleId}", new {
            name = "Unsafe", permissions = new[] { "engineering.manage" }, version = role.GetProperty("version") })).StatusCode);
    }
}
