using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Assets;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT38VisionReleaseTests
{
    private static Guid Id(JsonElement value)=>value.GetProperty("id").GetGuid();
    private static Guid Version(JsonElement value)=>value.GetProperty("version").GetGuid();
    private static string Manifest(Guid project,Guid profile,int revision,DateTimeOffset now)
    {
        var digest=new string('a',64);
        return JsonSerializer.Serialize(new
        {
            schemaVersion=1,revision,releaseReference="release-"+revision,approvalReference="offline-review",
            validUntil=now.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ"),inputSha256=new{config=digest,plan=digest,labels=digest,reports=digest},
            cameraConfigSha256=(string)null,projectId=project,profileRevision=profile,providerId="vendor",modelId="model",
            modelVersion=revision.ToString(),cameraId="camera",consentReference="consent",modelSha256=digest,
            sourceKind="held-out",selectedAt=now.AddMinutes(-10).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            datasetReference="dataset",labelReviewReference="label-review",
            minimums=new{minSamplesPerClass=10,minAccuracyBps=8000,minCoverageBps=9000,minPassRecallBps=8000,minFailRecallBps=8000}
        });
    }

    [Fact]
    public void Manifest_requires_exact_keys_bounded_values_and_valid_held_out_evidence()
    {
        var now=DateTimeOffset.UtcNow;
        var manifest=Manifest(Guid.NewGuid(),Guid.NewGuid(),1,now);
        Assert.Equal(1,VisionReleaseRules.Parse(manifest,now).Revision);
        foreach(var invalid in new[]{manifest.Replace("held-out","fixture"),manifest.Replace("\"schemaVersion\":1","\"schemaVersion\":1,\"schemaVersion\":1"),
            manifest.Replace("\"minSamplesPerClass\":10","\"minSamplesPerClass\":5001"),manifest.Replace("\"providerId\":\"vendor\"","\"providerId\":\"x y\""),
            manifest.Replace("\"modelId\":\"model\"","\"modelId\":\"model\",\"token\":\"secret\""),manifest+new string(' ',8192)})
            Assert.Throws<ArgumentException>(()=>VisionReleaseRules.Parse(invalid,now));
        Assert.Throws<ArgumentException>(()=>VisionReleaseRules.Parse(manifest,now.AddDays(2)));
    }

    [Fact]
    public async Task Registry_is_scoped_versioned_independently_approved_and_exports_only_active_selection()
    {
        await using var fixture=await Fixture.CreateAsync();
        var h=fixture.H;var owner=h.Client;
        var asset=await fixture.Asset(await fixture.Site("VISION"),"VISION");
        const string profiles="/api/v1/equipment-profiles";
        const string root="/api/v1/vision-releases";
        var profile=await Read(await owner.PostAsJsonAsync(profiles,new{assetId=asset,revision=1,name="Vision",manufacturer="Fixture",model="Fixture",documentReference="DOC"}));
        var approved=await Read(await owner.PostAsJsonAsync(profiles+"/"+Id(profile)+"/approve",new{version=Version(profile),approvalReference="REVIEW"}));
        var project=await Read(await owner.PostAsJsonAsync("/api/v1/engineering/project",new{profileId=Id(profile),data=new{code="VISION",name="Vision",reference="DOC",detail="Fixture"}}));
        var now=DateTimeOffset.UtcNow;
        var manifest=Manifest(Id(project),Version(approved),1,now);
        async Task<JsonElement> Save(string data)=>await Read(await owner.PostAsJsonAsync(root,new{manifest=data}));
        async Task<HttpResponseMessage> Act(HttpClient client,JsonElement row,string action)=>await client.PostAsJsonAsync(root+"/"+Id(row)+"/transition",new{version=Version(row),action,reference="REVIEW-"+action});
        async Task<JsonElement> Move(HttpClient client,JsonElement row,string action)=>await Read(await Act(client,row,action));
        async Task<JsonElement> Detail(Guid id)=>(await Read(await owner.GetAsync(root+"/"+id))).GetProperty("release");
        async Task<HttpClient> Login(string username)
        {
            var client=new HttpClient{BaseAddress=owner.BaseAddress};
            var response=await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username,password=IdentityHarness.AdminPassword});
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",(await Read(response)).GetProperty("token").GetString());
            return client;
        }
        Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(root)).StatusCode);
        var draft=await Save(manifest);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsJsonAsync(root,new{manifest})).StatusCode);
        var revised=await Read(await owner.PutAsJsonAsync(root+"/"+Id(draft),new{manifest=manifest+"\n",version=Version(draft)}));
        Assert.Equal(HttpStatusCode.Conflict,(await Act(owner,draft,"submit")).StatusCode);
        var submitted=await Move(owner,revised,"submit");
        Assert.Equal(HttpStatusCode.Conflict,(await Act(owner,submitted,"approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.GetAsync(root+"/"+Id(draft)+"/selection")).StatusCode);
        await Read(await owner.PostAsJsonAsync("/api/v1/identity/users",new{username="vision-review",displayName="Vision Review",password=IdentityHarness.AdminPassword,roleId=h.AdminRoleId}));
        using var reviewer=await Login("vision-review");
        var first=await Move(owner,await Move(reviewer,submitted,"approve"),"activate");
        var selection=await Read(await owner.GetAsync(root+"/"+Id(first)+"/selection"));
        Assert.Equal(manifest+"\n",selection.GetProperty("manifest").GetString());
        Assert.Equal(VisionReleaseRules.Parse(manifest+"\n",now).Sha256,selection.GetProperty("manifestSha256").GetString());
        var second=await Move(owner,await Move(reviewer,await Move(owner,await Save(Manifest(Id(project),Version(approved),2,now)),"submit"),"approve"),"activate");
        Assert.Equal(HttpStatusCode.Conflict,(await owner.GetAsync(root+"/"+Id(first)+"/selection")).StatusCode);
        var prior=await Detail(Id(first));
        Assert.Equal("superseded",prior.GetProperty("status").GetString());
        var rollback=await Move(owner,prior,"rollback");
        Assert.Equal(HttpStatusCode.OK,(await owner.GetAsync(root+"/"+Id(rollback)+"/selection")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.GetAsync(root+"/"+Id(second)+"/selection")).StatusCode);
        var revoked=await Move(owner,rollback,"revoke");
        Assert.Equal(HttpStatusCode.Conflict,(await Act(owner,revoked,"rollback")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.GetAsync(root+"/"+Id(first)+"/selection")).StatusCode);
        var list=await Read(await owner.GetAsync(root+"?search=release&status=superseded&sortBy=revision"));
        Assert.Equal(1,list.GetProperty("totalCount").GetInt32());
        Assert.Equal(2,list.GetProperty("unfilteredCount").GetInt32());
        await new PostgresLocalIdentity(h.Source,TimeProvider.System).ProvisionAsync(new(h.Scope.OrganizationId,Guid.NewGuid()),
            "Organization","Other","vision-other","Other",IdentityHarness.AdminPassword);
        using var outsider=await Login("vision-other");
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(root+"/"+Id(second))).StatusCode);
        Assert.Equal(0,(await Read(await outsider.GetAsync(root))).GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.PostAsJsonAsync(root,new{manifest})).StatusCode);
        await using var tamper=h.Source.CreateCommand("UPDATE vision_releases SET manifest='{}',version=gen_random_uuid() WHERE id=@id");
        tamper.Parameters.AddWithValue("id",Id(second));
        var ex=await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>tamper.ExecuteNonQueryAsync());
        Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation,ex.SqlState);
        await using var audit=h.Source.CreateCommand("SELECT count(*) FROM identity_events WHERE action LIKE 'vision-release.%'");
        Assert.True((long)(await audit.ExecuteScalarAsync())!>=12);
    }
}
