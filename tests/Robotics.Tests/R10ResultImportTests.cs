using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Assets;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R10ResultImportTests
{
    [Fact]
    public async Task Import_keeps_exact_manifest_as_draft_with_current_scoped_profile_and_provenance()
    {
        await using var f=await Fixture.CreateAsync();
        var asset=await f.Asset(await f.Site("RESULT-SITE"),"RESULT-ASSET");
        var profile=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new {assetId=asset,revision=1,name="Fixture",manufacturer="Maker",model="M",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+profileId+"/approve",new {version=profile.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
        var revision=approved.GetProperty("version").GetGuid();
        var project=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project",new {profileId,data=new {code="PROJ",name="Project",reference="R",detail="Fixture project"}}));
        var projectId=project.GetProperty("id").GetGuid();
        const string path="/api/v1/engineering/validation/import-result";
        byte[] Manifest(Guid rev,string kind="simulation",string code="RES-1")=>JsonSerializer.SerializeToUtf8Bytes(new
        {schemaVersion=1,resultKind=kind,projectId,profileRevision=rev,code,name="Result",externalResultId="SIM-42",summary="External test report",outcome="pass",occurredAt=DateTimeOffset.UtcNow.ToString("O")});
        object Request(byte[] bytes)=>new {base64=Convert.ToBase64String(bytes)};
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.PostAsJsonAsync(path,Request(Manifest(revision)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.PostAsJsonAsync(path,Request(Manifest(Guid.NewGuid())))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(path,Request(Manifest(revision,"unknown")))).StatusCode);
        var bytes=Manifest(revision);
        var saved=await Read(await f.H.Client.PostAsJsonAsync(path,Request(bytes)));
        var route="/api/v1/engineering/validation/"+saved.GetProperty("id").GetGuid();
        var record=await Read(await f.H.Client.GetAsync(route));
        Assert.Equal("external-simulation",record.GetProperty("evidenceSource").GetString());
        Assert.Equal("draft",record.GetProperty("lifecycle").GetString());
        Assert.True(record.GetProperty("importedResult").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(route+"/artifact/download")).StatusCode);
        var downloaded=await Read(await f.H.Client.GetAsync(route+"/artifact/download"));
        Assert.Equal(bytes,Convert.FromBase64String(downloaded.GetProperty("base64").GetString()!));
        Assert.Equal(StoredEvidenceRules.Digest(bytes),record.GetProperty("digest").GetString());
        Assert.Equal("verified",(await Read(await f.H.Client.GetAsync(route+"/artifact"))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(path,Request(bytes))).StatusCode);
        var inspection=await Read(await f.H.Client.PostAsJsonAsync(path,Request(Manifest(revision,"inspection","INS-1"))));
        var inspectionId=inspection.GetProperty("id").GetGuid();
        var inspectionRoute="/api/v1/engineering/validation/"+inspectionId;
        var observed=await Read(await f.H.Client.GetAsync(inspectionRoute));
        Assert.Equal("external-perception",observed.GetProperty("evidenceSource").GetString());
        Assert.Equal("inspection",observed.GetProperty("category").GetString());
        var invalidData=new {code="INS-2",name="Inspection",reference="EXT",detail="Reported result",category="site",outcome="pass",digest=observed.GetProperty("digest").GetString(),occurredAt=DateTimeOffset.UtcNow,evidenceSource="external-perception"};
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/validation",new {projectId,data=invalidData})).StatusCode);
        var edited=new {code="INS-1",name="Changed",reference="EXT",detail="Changed result",category="inspection",outcome="pass",digest=observed.GetProperty("digest").GetString(),occurredAt=DateTimeOffset.UtcNow,evidenceSource="external-perception"};
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PutAsJsonAsync(inspectionRoute,new {version=inspection.GetProperty("version").GetGuid(),data=edited})).StatusCode);
    }
}
