using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT41EdgeConfigurationReleaseTests
{
    private const string Root="/api/v1/edge-releases";
    private const string Edge="/api/v1/edge";
    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static Guid Id(JsonElement row)=>row.GetProperty("id").GetGuid();
    private static async Task<HttpResponseMessage> Device(IdentityHarness h,HttpMethod method,string path,string token,object body=null,string scheme="Edge")
    {
        using var req=new HttpRequestMessage(method,Edge+path);
        req.Headers.Authorization=new AuthenticationHeaderValue(scheme,token);
        if(body is not null)req.Content=JsonContent.Create(body);
        return await h.Anonymous.SendAsync(req);
    }

    [Fact]
    public async Task Managed_release_is_signed_scoped_versioned_and_exactly_acknowledged()
    {
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var path=Path.GetTempFileName();
        await File.WriteAllTextAsync(path,signer.ExportPkcs8PrivateKeyPem());
        try
        {
            await using var h=await IdentityHarness.CreateAsync(false,"--Edge:Enabled=true","--Edge:SigningKeyPath="+path);
            var site=Id(await Read(await h.Client.PostAsJsonAsync("/api/v1/workspace/sites",new{code="EDGE",name="Fixture"})));
            async Task<JsonElement> Register(string code)=>await Read(await h.Client.PostAsJsonAsync("/api/v1/edge-management",new{siteId=site,code,name="Gateway "+code}));
            async Task<string> Enroll(JsonElement row)=>(await Read(await Device(h,HttpMethod.Post,"/enroll",row.GetProperty("enrollmentCode").GetString(),scheme:"EdgeEnrollment"))).GetProperty("deviceToken").GetString();
            var gateway=await Register("A"); var other=await Register("B");
            async Task<HttpResponseMessage> Issue(Guid edgeId,Guid? previousReleaseId,int leaseHours=1,Guid? expected=null)=>
                await h.Client.PostAsJsonAsync(Root,new{edgeId,expectedGatewayVersion=expected??gateway.GetProperty("version").GetGuid(),previousReleaseId,leaseHours,approvalReference="SITE-APPROVED"});
            Assert.Equal(HttpStatusCode.Conflict,(await Issue(Id(gateway),null)).StatusCode);
            var token=await Enroll(gateway);var otherToken=await Enroll(other);
            const string healthPath="/api/v1/workspace/health-summary";
            var before=await Read(await h.Client.GetAsync(healthPath));
            Assert.Equal(2,before.GetProperty("activeGateways").GetInt64());
            Assert.Equal(2,before.GetProperty("staleOrUnseenGateways").GetInt64());
            Assert.Equal(HttpStatusCode.NoContent,(await Device(h,HttpMethod.Post,"/heartbeat",token,
                new{sequence=1,sampledAt=DateTimeOffset.UtcNow,quality="good",status="degraded"})).StatusCode);
            var health=await Read(await h.Client.GetAsync(healthPath));
            Assert.Equal(1,health.GetProperty("recentlySeenGateways").GetInt64());
            Assert.Equal(1,health.GetProperty("recentlyDegradedGateways").GetInt64());
            Assert.Equal(1,health.GetProperty("staleOrUnseenGateways").GetInt64());
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(Root)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.PostAsJsonAsync(Root,new{edgeId=Id(gateway),leaseHours=1,approvalReference="x"})).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await Issue(Id(gateway),null,25)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await Issue(Guid.NewGuid(),null)).StatusCode);
            var legacy=await Read(await Device(h,HttpMethod.Get,"/configuration",token));
            Assert.False(JsonDocument.Parse(Convert.FromBase64String(legacy.GetProperty("payload").GetString())).RootElement.TryGetProperty("releaseId",out _));
            var release=await Read(await Issue(Id(gateway),null));
            var releaseId=Id(release);
            async Task<JsonElement> Detail(Guid id)=>await Read(await h.Client.GetAsync(Root+"/"+id));
            Assert.Equal("pending",(await Detail(releaseId)).GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.Conflict,(await Issue(Id(gateway),null)).StatusCode);
            var envelope=await Read(await Device(h,HttpMethod.Get,"/configuration",token));
            var body=Convert.FromBase64String(envelope.GetProperty("payload").GetString());
            var signature=Convert.FromBase64String(envelope.GetProperty("signature").GetString());
            Assert.True(signer.VerifyData(body,signature,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            var cfg=JsonDocument.Parse(body).RootElement;
            Assert.Equal(releaseId,cfg.GetProperty("releaseId").GetGuid());
            Assert.Equal(1,cfg.GetProperty("releaseSequence").GetInt32());
            Assert.Equal("read-only",cfg.GetProperty("mode").GetString());
            Assert.Equal(TimeSpan.FromHours(1),cfg.GetProperty("expiresAt").GetDateTimeOffset()-cfg.GetProperty("issuedAt").GetDateTimeOffset());
            var digest=Convert.ToHexStringLower(SHA256.HashData(body));
            var ack=new{releaseId,releaseSequence=1,payloadSha256=digest};
            Assert.Equal("awaiting-acknowledgement",(await Detail(releaseId)).GetProperty("status").GetString());
            Assert.Equal(envelope.GetRawText(),(await Read(await Device(h,HttpMethod.Get,"/configuration",token))).GetRawText());
            Assert.Equal(HttpStatusCode.Conflict,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",otherToken,ack)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",token,new{releaseId,releaseSequence=1,payloadSha256=new string('a',64)})).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",token,ack)).StatusCode);
            var acknowledged=await Detail(releaseId);
            Assert.Equal("acknowledged",acknowledged.GetProperty("status").GetString());
            Assert.Equal(digest,acknowledged.GetProperty("payloadSha256").GetString());
            Assert.Equal(HttpStatusCode.NoContent,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",token,ack)).StatusCode);
            Assert.Equal(acknowledged.GetProperty("acknowledgedAt").GetDateTimeOffset(),(await Detail(releaseId)).GetProperty("acknowledgedAt").GetDateTimeOffset());
            var second=Id(await Read(await Issue(Id(gateway),releaseId,6)));
            Assert.Equal("superseded",(await Detail(releaseId)).GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.Conflict,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",token,ack)).StatusCode);
            var secondPayload=Convert.FromBase64String((await Read(await Device(h,HttpMethod.Get,"/configuration",token))).GetProperty("payload").GetString());
            var secondAck=new{releaseId=second,releaseSequence=2,payloadSha256=Convert.ToHexStringLower(SHA256.HashData(secondPayload))};
            Assert.Equal(HttpStatusCode.NoContent,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",token,secondAck)).StatusCode);
            var listing=await Read(await h.Client.GetAsync(Root+"?search=SITE-APPROVED&status=acknowledged&sortBy=sequence&createdBy="+h.AdminId));
            Assert.Equal(1,listing.GetProperty("totalCount").GetInt32());
            Assert.Equal(2,listing.GetProperty("unfilteredCount").GetInt32());

            await new PostgresLocalIdentity(h.Source,TimeProvider.System).ProvisionAsync(new(h.Scope.OrganizationId,Guid.NewGuid()),
                "Organization","Other","edge-other","Other",IdentityHarness.AdminPassword);
            using var outsider=new HttpClient{BaseAddress=h.Client.BaseAddress};
            var session=await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="edge-other",password=IdentityHarness.AdminPassword}));
            outsider.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",session.GetProperty("token").GetString());
            Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(Root+"/"+releaseId)).StatusCode);
            Assert.Equal(0,(await Read(await outsider.GetAsync(Root))).GetProperty("totalCount").GetInt32());
            Assert.Equal(HttpStatusCode.NotFound,(await outsider.PostAsJsonAsync(Root,new{edgeId=Id(gateway),expectedGatewayVersion=gateway.GetProperty("version").GetGuid(),previousReleaseId=second,leaseHours=24,approvalReference="x"})).StatusCode);

            Assert.Equal(0,(await Read(await outsider.GetAsync(healthPath))).GetProperty("registeredGateways").GetInt64());
            // Rollback is a newly approved, monotonic release, not a replay of the old envelope.
            var rollback = new {edgeId=Id(gateway),expectedGatewayVersion=gateway.GetProperty("version").GetGuid(),
                previousReleaseId=second,leaseHours=1,approvalReference="ROLLBACK-APPROVED",restoreReleaseId=releaseId};
            Assert.Equal(HttpStatusCode.NotFound,(await outsider.PostAsJsonAsync(Root,rollback)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(Root,rollback with {leaseHours=24})).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(Root,rollback with {restoreReleaseId=Guid.NewGuid()})).StatusCode);
            var restored = Id(await Read(await h.Client.PostAsJsonAsync(Root,rollback)));
            var restoredRow=await Detail(restored);
            Assert.Equal(releaseId,restoredRow.GetProperty("restoreReleaseId").GetGuid());
            Assert.Equal(3,restoredRow.GetProperty("sequence").GetInt32());
            Assert.Equal(1,restoredRow.GetProperty("leaseHours").GetInt32());
            Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(Root,rollback)).StatusCode);
            var restoredPayload=Convert.FromBase64String((await Read(await Device(h,HttpMethod.Get,"/configuration",token))).GetProperty("payload").GetString());
            var restoredConfig=JsonDocument.Parse(restoredPayload).RootElement;
            Assert.Equal(restored,restoredConfig.GetProperty("releaseId").GetGuid());
            Assert.Equal(3,restoredConfig.GetProperty("releaseSequence").GetInt32());
            Assert.Equal(HttpStatusCode.Conflict,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",token,ack)).StatusCode);

            await using(var tamper=h.Source.CreateCommand("UPDATE edge_configuration_releases SET lease_hours=24 WHERE id=@id"))
            {
                tamper.Parameters.AddWithValue("id",releaseId);
                Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation,(await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>tamper.ExecuteNonQueryAsync())).SqlState);
            }
            await using(var tamper=h.Source.CreateCommand("UPDATE edge_configuration_deliveries SET acknowledged_at=NULL WHERE release_id=@id"))
            {
                tamper.Parameters.AddWithValue("id",releaseId);
                Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation,(await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>tamper.ExecuteNonQueryAsync())).SqlState);
            }
            var renewed=await Read(await h.Client.PostAsJsonAsync("/api/v1/edge-management/"+Id(gateway)+"/enrollment",new{version=gateway.GetProperty("version").GetGuid()}));
            Assert.Equal(HttpStatusCode.Unauthorized,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",token,secondAck)).StatusCode);
            Assert.Equal("generation-ended",(await Detail(restored)).GetProperty("status").GetString());
            var newToken=await Enroll(renewed);
            Assert.Equal(HttpStatusCode.Conflict,(await Device(h,HttpMethod.Get,"/configuration",newToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await Device(h,HttpMethod.Post,"/configuration/acknowledgement",newToken,secondAck)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await Issue(Id(gateway),restored,24)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(Root,rollback with
                {previousReleaseId=restored,expectedGatewayVersion=renewed.GetProperty("version").GetGuid()})).StatusCode);
            await Read(await Issue(Id(gateway),restored,24,renewed.GetProperty("version").GetGuid()));
            Assert.Equal(HttpStatusCode.OK,(await Device(h,HttpMethod.Get,"/configuration",newToken)).StatusCode);
            await using var audit=h.Source.CreateCommand("SELECT COUNT(*) FROM identity_events WHERE action='edge.configuration.acknowledged'");
            Assert.Equal(2L,(long)(await audit.ExecuteScalarAsync())!);
        }
        finally{File.Delete(path);}
    }
}
