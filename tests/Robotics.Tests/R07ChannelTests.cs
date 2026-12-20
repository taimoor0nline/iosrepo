using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Robotics.Tests;

public sealed class R07ChannelTests
{
    internal const string Channels = "/api/v1/channels";
    internal const string DeviceChannels = "/api/v1/edge/channels";
    internal static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal sealed class Fixture : IAsyncDisposable
    {
        public IdentityHarness H { get; }
        private readonly string path;
        private Fixture(IdentityHarness h, string path) => (H, this.path) = (h, path);
        public static async Task<Fixture> CreateAsync()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var path = Path.GetTempFileName();
            await File.WriteAllTextAsync(path, key.ExportPkcs8PrivateKeyPem());
            try { return new(await IdentityHarness.CreateAsync(false, "--Edge:Enabled=true", "--Edge:SigningKeyPath=" + path), path); }
            catch { File.Delete(path); throw; }
        }
        public async ValueTask DisposeAsync() { await H.DisposeAsync(); File.Delete(path); }
        public async Task<Guid> Site(string code) => (await Read(await H.Client.PostAsJsonAsync("/api/v1/workspace/sites", new { code, name=code }))).GetProperty("id").GetGuid();
        public async Task<Guid> Asset(Guid site, string code)
        {
            var id = Guid.NewGuid();
            await using var cmd = H.Source.CreateCommand("""
                INSERT INTO assets(id,organization_id,workspace_id,site_id,code,name,status,created_by,updated_by,created_at,updated_at,version)
                VALUES (@id,@org,@work,@site,@code,@code,0,@actor,@actor,now(),now(),gen_random_uuid())
                """);
            cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("org", H.Scope.OrganizationId);
            cmd.Parameters.AddWithValue("work", H.Scope.WorkspaceId); cmd.Parameters.AddWithValue("site", site);
            cmd.Parameters.AddWithValue("code", code); cmd.Parameters.AddWithValue("actor", H.AdminId);
            await cmd.ExecuteNonQueryAsync();
            return id;
        }
        public async Task<(Guid Id, string Token, Guid Version)> Gateway(Guid site, string code)
        {
            var result = await Read(await H.Client.PostAsJsonAsync("/api/v1/edge-management", new { code, name=code, siteId=site }));
            var enrolled = await Read(await Send(HttpMethod.Post, "/api/v1/edge/enroll", result.GetProperty("enrollmentCode").GetString()!, scheme:"EdgeEnrollment"));
            return (result.GetProperty("id").GetGuid(), enrolled.GetProperty("deviceToken").GetString()!,result.GetProperty("version").GetGuid());
        }
        public async Task<HttpResponseMessage> Send(HttpMethod method, string route, string token, object body = null, string scheme = "Edge")
        {
            using var req = new HttpRequestMessage(method, route);
            req.Headers.Authorization = new AuthenticationHeaderValue(scheme, token);
            if (body != null) req.Content = JsonContent.Create(body);
            return await H.Anonymous.SendAsync(req);
        }
    }
    internal static object Mapping(Guid assetId, Guid gatewayId, string protocol = "mqtt", int minIntervalSeconds=5, string code="TEMP") =>
        new { assetId, gatewayId, code, name="Temperature", protocol, sourceRef="sensor.temperature", unit="Cel", sourceKind="fixture", minIntervalSeconds };

    [Fact]
    public async Task Only_approved_same_site_mapping_is_available_to_its_enrolled_gateway()
    {
        await using var f = await Fixture.CreateAsync();
        var s1 = await f.Site("S1");
        var s2 = await f.Site("S2");
        var asset = await f.Asset(s1,"A1");
        var gateway = await f.Gateway(s1,"GW1");
        var other = await f.Gateway(s2,"GW2");
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(Channels)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,other.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,gateway.Id,"modbus-write"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,gateway.Id,minIntervalSeconds:0))).StatusCode);
        var draft = await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,gateway.Id)));
        var id = draft.GetProperty("id").GetGuid();
        var version = draft.GetProperty("version").GetGuid();
        Assert.Empty((await Read(await f.Send(HttpMethod.Get,DeviceChannels,gateway.Token))).EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,gateway.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/approve",new { version=Guid.NewGuid(),approvalReference="LAB-1" })).StatusCode);
        var approved = await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/approve",new { version,approvalReference="LAB-1" }));
        var items = await Read(await f.Send(HttpMethod.Get,DeviceChannels,gateway.Token));
        Assert.Equal(id,items[0].GetProperty("id").GetGuid());
        Assert.Equal("fixture",items[0].GetProperty("sourceKind").GetString());
        Assert.Equal(approved.GetProperty("version").GetGuid(),items[0].GetProperty("approvedRevision").GetGuid());
        Assert.Empty((await Read(await f.Send(HttpMethod.Get,DeviceChannels,other.Token))).EnumerateArray());
        var list = await Read(await f.H.Client.GetAsync(Channels+"?status=approved&search=TEMP&sortBy=code&createdBy="+f.H.AdminId));
        Assert.Equal(1,list.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.Send(HttpMethod.Get,Channels,gateway.Token)).StatusCode);
        await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/retire",new { version=approved.GetProperty("version").GetGuid() }));
        Assert.Empty((await Read(await f.Send(HttpMethod.Get,DeviceChannels,gateway.Token))).EnumerateArray());
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/edge-management/"+gateway.Id+"/revoke",new { version=gateway.Version }));
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.Send(HttpMethod.Get,DeviceChannels,gateway.Token)).StatusCode);
    }
}
