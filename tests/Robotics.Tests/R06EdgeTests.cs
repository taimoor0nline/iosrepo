using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Robotics.Application.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class R06EdgeTests
{
    private const string Admin = "/api/v1/edge-management";
    private const string Device = "/api/v1/edge";

    private sealed class Fixture : IAsyncDisposable
    {
        public IdentityHarness Harness { get; }
        public ECDsa Signer { get; }
        private readonly string path;
        private Fixture(IdentityHarness harness, ECDsa signer, string path) =>
            (Harness, Signer, this.path) = (harness, signer, path);
        public static async Task<Fixture> CreateAsync()
        {
            var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var path = Path.GetTempFileName();
            await File.WriteAllTextAsync(path, signer.ExportPkcs8PrivateKeyPem());
            try
            {
                return new(await IdentityHarness.CreateAsync(false,
                    "--Edge:Enabled=true", "--Edge:SigningKeyPath=" + path), signer, path);
            }
            catch { signer.Dispose(); File.Delete(path); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            await Harness.DisposeAsync(); Signer.Dispose(); File.Delete(path);
        }
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task<Guid> Site(IdentityHarness h) =>
        (await Read(await h.Client.PostAsJsonAsync("/api/v1/workspace/sites",
            new { code = "SITE", name = "Workshop" }))).GetProperty("id").GetGuid();
    private static async Task<JsonElement> Register(IdentityHarness h, Guid site, string code = "GW-01") =>
        await Read(await h.Client.PostAsJsonAsync(Admin,
            new { code, name = "Gateway " + code, siteId = site, workspaceId = Guid.NewGuid() }));
    private static async Task<HttpResponseMessage> Send(IdentityHarness h, HttpMethod method, string route,
        string scheme, string key, object body = null)
    {
        using var request = new HttpRequestMessage(method, route);
        request.Headers.Authorization = new AuthenticationHeaderValue(scheme, key);
        if (body != null) request.Content = JsonContent.Create(body);
        return await h.Anonymous.SendAsync(request);
    }
    private static Task<HttpResponseMessage> Enroll(IdentityHarness h, JsonElement registration) =>
        Send(h, HttpMethod.Post, Device + "/enroll", "EdgeEnrollment", registration.GetProperty("enrollmentCode").GetString()!);
    private static object Beat(long sequence, string quality = "good") =>
        new { sequence, sampledAt = DateTimeOffset.UtcNow, quality, status = "ready" };

    [Fact]
    public async Task Enrollment_is_single_use_signed_configuration_is_scoped_and_revocation_blocks_device()
    {
        await using var f = await Fixture.CreateAsync();
        var h = f.Harness;
        var site = await Site(h);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Admin)).StatusCode);
        var registration = await Register(h, site);
        var id = registration.GetProperty("id").GetGuid();
        var version = registration.GetProperty("version").GetGuid();
        var code = registration.GetProperty("enrollmentCode").GetString()!;
        var detail = await Read(await h.Client.GetAsync(Admin + "/" + id));
        Assert.Equal("pending", detail.GetProperty("lifecycle").GetString());
        Assert.DoesNotContain(code, detail.GetRawText());
        Assert.Equal(h.AdminId, detail.GetProperty("createdBy").GetGuid());
        var device = await Read(await Enroll(h, registration));
        var token = device.GetProperty("deviceToken").GetString()!;
        Assert.Equal(id, device.GetProperty("deviceId").GetGuid());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Enroll(h, registration)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(h, HttpMethod.Get, "/api/v1/assets/", "Bearer", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Client.GetAsync(Device + "/configuration")).StatusCode);
        var envelope = await Read(await Send(h, HttpMethod.Get, Device + "/configuration", "Edge", token));
        var payload = Convert.FromBase64String(envelope.GetProperty("payload").GetString()!);
        var sig = Convert.FromBase64String(envelope.GetProperty("signature").GetString()!);
        Assert.True(f.Signer.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        var config = JsonDocument.Parse(payload).RootElement;
        Assert.Equal("read-only", config.GetProperty("mode").GetString());
        Assert.Equal(site, config.GetProperty("siteId").GetGuid());
        Assert.Equal(h.Scope.OrganizationId, config.GetProperty("organizationId").GetGuid());
        Assert.Equal(h.Scope.WorkspaceId, config.GetProperty("workspaceId").GetGuid());
        Assert.Equal(id, config.GetProperty("deviceId").GetGuid());
        Assert.Equal(1, config.GetProperty("schemaVersion").GetInt32());
        Assert.True(config.GetProperty("expiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(h, HttpMethod.Post, Device + "/heartbeat", "Edge", token, Beat(1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(h, HttpMethod.Post, Device + "/heartbeat", "Edge", token, Beat(1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(h, HttpMethod.Post, Device + "/heartbeat", "Edge", token, Beat(2, "invalid"))).StatusCode);
        detail = await Read(await h.Client.GetAsync(Admin + "/" + id));
        Assert.Equal("online", detail.GetProperty("connection").GetString());
        Assert.Equal("active", detail.GetProperty("lifecycle").GetString());
        Assert.Equal("good", detail.GetProperty("quality").GetString());
        Assert.DoesNotContain(token, detail.GetRawText());
        // Runtime heartbeats must not cause optimistic concurrency conflicts on administrative metadata.
        Assert.Equal(version, detail.GetProperty("version").GetGuid());
        var revoked = await Read(await h.Client.PostAsJsonAsync(Admin + "/" + id + "/revoke", new { version }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(h, HttpMethod.Get, Device + "/configuration", "Edge", token)).StatusCode);
        var renewal = await Read(await h.Client.PostAsJsonAsync(Admin + "/" + id + "/enrollment", new { version = revoked.GetProperty("version").GetGuid() }));
        Assert.NotEqual(code, renewal.GetProperty("enrollmentCode").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(h, HttpMethod.Post, Device + "/heartbeat", "Edge", token, Beat(2))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PostAsJsonAsync(Admin + "/" + id + "/revoke", new { version })).StatusCode);
    }

    [Fact]
    public async Task Concurrent_enrollment_and_expired_codes_cannot_create_extra_credentials()
    {
        await using var f = await Fixture.CreateAsync();
        var h = f.Harness;
        var site = await Site(h);
        var registration = await Register(h, site);
        var attempts = await Task.WhenAll(Enroll(h, registration), Enroll(h, registration));
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.Unauthorized);
        var expired = await Register(h, site, "GW-02");
        await using (var cmd = h.Source.CreateCommand("UPDATE edge_credentials SET enrollment_expires_at=now()-interval '1 minute' WHERE edge_id=@id"))
        {
            cmd.Parameters.AddWithValue("id", expired.GetProperty("id").GetGuid());
            await cmd.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await Enroll(h, expired)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync(Admin, new { code = "bad", name = "bad", siteId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PostAsJsonAsync(Admin, new { code = "GW-01", name = "Duplicate", siteId = site })).StatusCode);
        var list = await Read(await h.Client.GetAsync(Admin + "?search=GW-02&pageSize=10&sortBy=code&createdBy=" + h.AdminId));
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, list.GetProperty("unfilteredCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.GetAsync(Admin + "?sortBy=invalid")).StatusCode);
        await using var read = h.Source.CreateCommand("SELECT count(*) FROM edge_credentials WHERE octet_length(device_digest)=32");
        Assert.Equal(1L, (long)(await read.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Management_scope_and_human_role_are_enforced_and_stale_status_is_not_online()
    {
        await using var f = await Fixture.CreateAsync();
        var h = f.Harness;
        var site = await Site(h);
        var reg = await Register(h, site);
        var id = reg.GetProperty("id").GetGuid();
        var device = await Read(await Enroll(h, reg));
        var token = device.GetProperty("deviceToken").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await Send(h, HttpMethod.Post, Device + "/heartbeat", "Edge", token, Beat(1))).StatusCode);
        await using (var c = h.Source.CreateCommand("UPDATE edge_credentials SET last_seen_at=now()-interval '2 minutes' WHERE edge_id=@id"))
        {
            c.Parameters.AddWithValue("id",id);
            await c.ExecuteNonQueryAsync();
        }
        Assert.Equal("offline", (await Read(await h.Client.GetAsync(Admin + "/" + id))).GetProperty("connection").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(h, HttpMethod.Post, Device + "/heartbeat", "Edge", token,
            new { sequence=2, sampledAt=DateTimeOffset.UtcNow.AddHours(2), quality="good",status="ready" })).StatusCode);
        var provision = new Robotics.Infrastructure.Identity.PostgresLocalIdentity(h.Source,TimeProvider.System);
        var other = new Robotics.Domain.Records.RecordScope(h.Scope.OrganizationId,Guid.NewGuid());
        await provision.ProvisionAsync(other,"Organization","Other workspace","other-admin","Other admin",IdentityHarness.AdminPassword);
        using var otherClient = new HttpClient { BaseAddress=h.Client.BaseAddress };
        var session = await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new { username="other-admin",password=IdentityHarness.AdminPassword }));
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",session.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await otherClient.GetAsync(Admin+"/"+id)).StatusCode);
        Assert.Equal(0,(await Read(await otherClient.GetAsync(Admin))).GetProperty("unfilteredCount").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound,(await otherClient.PostAsJsonAsync(Admin,new {code="OTHER",name="Other",siteId=site})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await otherClient.PostAsJsonAsync(Admin+"/"+id+"/revoke",new {version=reg.GetProperty("version").GetGuid()})).StatusCode);
        var role=await Read(await h.Client.PostAsJsonAsync("/api/v1/identity/roles",new CreateRole("Reader",[Permissions.RegistryRead])));
        await Read(await h.Client.PostAsJsonAsync("/api/v1/identity/users",
            new CreateUser("reader","Reader",IdentityHarness.AdminPassword,role.GetProperty("id").GetGuid())));
        var reader=await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="reader",password=IdentityHarness.AdminPassword}));
        Assert.Equal(HttpStatusCode.Forbidden,(await Send(h,HttpMethod.Get,Admin,"Bearer",reader.GetProperty("token").GetString())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await Send(h,HttpMethod.Get,Admin,"Edge",token)).StatusCode);
    }

    [Fact]
    public async Task Gateway_management_requires_authorized_human_and_feature_disabled_is_fail_closed()
    {
        await using var h = await IdentityHarness.CreateAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await h.Client.GetAsync(Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Send(h, HttpMethod.Post, Device + "/enroll", "EdgeEnrollment", "ae_" + new string('0',64))).StatusCode);
    }
}
