using System.Net;
using System.Net.Http.Json;
using Robotics.Application.Assets;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R24StoredEvidenceTests
{
    [Fact]
    public async Task Stored_artifact_matches_exact_bytes_is_versioned_and_cannot_be_replaced()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("SITE");var asset=await f.Asset(site,"ASSET");
        var profile=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new {assetId=asset,revision=1,name="Fixture",manufacturer="Maker",model="M",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+profileId+"/approve",new {version=profile.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
        var project=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project",new {profileId,data=new {code="PROJ",name="Project",reference="R",detail="Fixture project"}}));
        var bytes=Enumerable.Range(0,65536).Select(i=>(byte)(i%251)).ToArray();
        var digest=StoredEvidenceRules.Digest(bytes);
        var data=new {code="TEST",name="SIL",reference="Fixture run",detail="Report",category="sil",outcome="pass",digest,occurredAt=DateTimeOffset.UtcNow,evidenceSource="fixture"};
        var record=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/validation",new {projectId=project.GetProperty("id").GetGuid(),data}));
        var id=record.GetProperty("id").GetGuid();var version=record.GetProperty("version").GetGuid();
        var route="/api/v1/engineering/validation/"+id;
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(route+"/artifact")).StatusCode);
        Assert.Equal("not-stored",(await Read(await f.H.Client.GetAsync(route+"/artifact"))).GetProperty("state").GetString());
        object File(byte[] payload,Guid v)=>new {version=v,fileName="fixture.txt",base64=Convert.ToBase64String(payload)};
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(route+"/artifact",File("wrong"u8.ToArray(),version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(route+"/artifact",File(new byte[StoredEvidenceRules.MaxBytes+1],version))).StatusCode);
        var saved=await Read(await f.H.Client.PostAsJsonAsync(route+"/artifact",File(bytes,version)));
        var verified=await Read(await f.H.Client.GetAsync(route+"/artifact"));
        Assert.Equal("verified",verified.GetProperty("state").GetString());
        Assert.Equal(digest,verified.GetProperty("storedDigest").GetString());
        Assert.Equal(bytes.Length,verified.GetProperty("size").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(route+"/artifact",File(bytes,saved.GetProperty("version").GetGuid()))).StatusCode);
        var changed=new {data.code,data.name,data.reference,data.detail,data.category,data.outcome,digest=new string('0',64),data.occurredAt,data.evidenceSource};
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PutAsJsonAsync(route,new {version=saved.GetProperty("version").GetGuid(),data=changed})).StatusCode);
        await Read(await f.H.Client.PostAsJsonAsync(route+"/review",new {version=saved.GetProperty("version").GetGuid(),reviewReference="Review"}));
        Assert.Equal("verified",(await Read(await f.H.Client.GetAsync(route+"/artifact"))).GetProperty("state").GetString());
    }
}
