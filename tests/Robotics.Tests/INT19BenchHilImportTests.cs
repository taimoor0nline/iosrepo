using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Robotics.Application.Assets;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT19BenchHilImportTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static BenchHilResultManifest Manifest(string kind,Guid projectId,Guid projectVersion,Guid profileRevision,Guid caseId,Guid caseVersion,string code)=>
        new(1,kind,projectId,projectVersion,profileRevision,caseId,caseVersion,code,"Reported fixture arithmetic",
            "RUN-REFERENCE","RIG-REFERENCE","PROCEDURE-REFERENCE","CALIBRATION-REFERENCE","ROLLBACK-REFERENCE","measured",
            DateTimeOffset.UtcNow.AddMinutes(-2).ToString("O"),DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"),
            [new("reported-metric","count",5,0,10)]);
    private static byte[] Bytes(BenchHilResultManifest m)=>JsonSerializer.SerializeToUtf8Bytes(m,Json);
    private static ImportResultManifest Request(BenchHilResultManifest m)=>new(Convert.ToBase64String(Bytes(m)));

    [Fact]
    public void Parser_derives_inclusive_outcome_and_rejects_invalid_provenance_and_limits()
    {
        var m=Manifest("bench",Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"BENCH");
        var now=DateTimeOffset.UtcNow;
        var valid=ExternalResultRules.Parse(Request(m),now);
        Assert.Equal("pass",valid.Record.Data.Outcome);
        Assert.Equal("measured",valid.Record.Data.EvidenceSource);
        Assert.Equal(m.TestCaseId,valid.CaseBinding!.TestCaseId);
        Assert.Equal("fail",ExternalResultRules.Parse(Request(m with {Measurements=[new("metric","count",11,0,10)]}),now).Record.Data.Outcome);
        Assert.Equal("pass",ExternalResultRules.Parse(Request(m with {Measurements=[new("metric","count",10,0,10)]}),now).Record.Data.Outcome);
        foreach(var invalid in new[]{m with {EvidenceSource="fixture"},m with {TestCaseVersion=Guid.Empty},
            m with {Measurements=[]},m with {Measurements=[new("metric","count",1,10,0)]},
            m with {Measurements=[new("metric","count",null,0,10)]},
            m with {Measurements=[new("metric","count",1,0,10),new("METRIC","count",2,0,10)]},
            m with {StartedAt=now.ToString("O")}})
            Assert.Throws<ArgumentException>(()=>ExternalResultRules.Parse(Request(invalid),now));
        var duplicate=Encoding.UTF8.GetString(Bytes(m)).Replace("\"observed\":5","\"observed\":5,\"observed\":6");
        Assert.Throws<ArgumentException>(()=>ExternalResultRules.Parse(new(Convert.ToBase64String(Encoding.UTF8.GetBytes(duplicate))),now));
    }

    [Theory]
    [InlineData("bench","10.00000000000000000000000000001")]
    [InlineData("hil","-1e-40")]
    [InlineData("hil","7.92281625142643375935439503351")]
    public void Physical_values_that_round_during_conversion_cannot_be_accepted(string kind,string value)
    {
        var m=Manifest(kind,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"EXACT");
        var json=Encoding.UTF8.GetString(Bytes(m));
        ImportResultManifest Report(string number)=>new(Convert.ToBase64String(Encoding.UTF8.GetBytes(
            json.Replace("\"observed\":5","\"observed\":"+number))));
        Assert.Throws<ArgumentException>(()=>ExternalResultRules.Parse(Report(value),DateTimeOffset.UtcNow));
        Assert.Equal("pass",ExternalResultRules.Parse(Report("5.00e-1"),DateTimeOffset.UtcNow).Record.Data.Outcome);
        Assert.Equal("pass",ExternalResultRules.Parse(Report("1e-28"),DateTimeOffset.UtcNow).Record.Data.Outcome);
    }

    [Theory]
    [InlineData("site")]
    [InlineData("bench")]
    [InlineData("hil")]
    public async Task Import_retains_bytes_binds_reviewed_exact_case_atomically_and_requires_independent_review(string kind)
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("PHYSICAL");
        var asset=await f.Asset(site,"PHYSICAL");
        var profile=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new{assetId=asset,revision=1,name="Fixture",manufacturer="Maker",model="Model",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+profileId+"/approve",new{version=profile.GetProperty("version").GetGuid(),approvalReference="REFERENCE"}));
        var revision=approved.GetProperty("version").GetGuid();
        var project=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project",new{profileId,data=new{code="P",name="Fixture",reference="REFERENCE",detail="Software fixture only"}}));
        var projectId=project.GetProperty("id").GetGuid();
        var draft=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/test-case",new{projectId,data=new{code="CASE",name="Instrument report",category=kind,reference="PROCEDURE",detail="Reported comparison only"}}));
        var caseId=draft.GetProperty("id").GetGuid();
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/identity/users",new{username="reviewer",displayName="Independent reviewer",password=IdentityHarness.AdminPassword,roleId=f.H.AdminRoleId}));
        var login=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="reviewer",password=IdentityHarness.AdminPassword}));
        using var reviewer=new HttpClient{BaseAddress=f.H.Client.BaseAddress};
        reviewer.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("token").GetString());
        var reviewed=await Read(await reviewer.PostAsJsonAsync("/api/v1/engineering/test-case/"+caseId+"/review",new{version=draft.GetProperty("version").GetGuid(),reviewReference="CASE-REVIEW"}));
        var m=Manifest(kind,projectId,project.GetProperty("version").GetGuid(),revision,caseId,reviewed.GetProperty("version").GetGuid(),"RUN");
        const string import="/api/v1/engineering/validation/import-result";
        if(kind=="site")
        {
            Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(import,Request(m))).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(import,Request(m with{SiteId=Guid.NewGuid()}))).StatusCode);
            m=m with {SiteId=site};
        }
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.PostAsJsonAsync(import,Request(m))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(import,Request(m with{TestCaseVersion=Guid.NewGuid()}))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.PostAsJsonAsync(import,Request(m with{ProjectVersion=Guid.NewGuid()}))).StatusCode);
        if(kind!="site")Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(import,Request(m with{ResultKind=kind=="bench"?"hil":"bench"}))).StatusCode);
        // Same code succeeds after failed imports, demonstrating transactional rollback.
        var saved=await Read(await f.H.Client.PostAsJsonAsync(import,Request(m)));
        var path="/api/v1/engineering/validation/"+saved.GetProperty("id").GetGuid();
        var record=await Read(await f.H.Client.GetAsync(path));
        Assert.Equal("draft",record.GetProperty("lifecycle").GetString());
        Assert.Equal(caseId,record.GetProperty("testCaseId").GetGuid());
        Assert.Equal(m.TestCaseVersion,record.GetProperty("testCaseVersion").GetGuid());
        Assert.True(record.GetProperty("importedResult").GetBoolean());
        Assert.Equal(m.RollbackReference,record.GetProperty("rollbackReference").GetString());
        Assert.Equal("pass",record.GetProperty("outcome").GetString());
        var artifact=await Read(await f.H.Client.GetAsync(path+"/artifact/download"));
        Assert.Equal(Bytes(m),Convert.FromBase64String(artifact.GetProperty("base64").GetString()!));
        var review=new{version=saved.GetProperty("version").GetGuid(),reviewReference="INDEPENDENT-REVIEW"};
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(path+"/review",review)).StatusCode);
        await Read(await reviewer.PostAsJsonAsync(path+"/review",review));
        var report=await Read(await f.H.Client.GetAsync("/api/v1/engineering/project/"+projectId+"/pilot-evidence"));
        Assert.Equal("not-established-by-report",report.GetProperty("physicalAcceptance").GetString());
    }
}
