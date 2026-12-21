using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Assets;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT24CommissioningTests
{
    [Fact]
    public async Task Submission_is_bound_to_current_evidence_and_requires_another_actor()
    {
        await using var f=await Fixture.CreateAsync();
        var author=f.H.Client;
        var asset=await f.Asset(await f.Site("INT24"),"PUMP");
        var profile=await Read(await author.PostAsJsonAsync("/api/v1/equipment-profiles",new{
            assetId=asset,revision=1,name="Test profile",manufacturer="Fixture",model="M",documentReference="DOC"}));
        Guid Id(JsonElement e)=>e.GetProperty("id").GetGuid();
        Guid Version(JsonElement e)=>e.GetProperty("version").GetGuid();
        await Read(await author.PostAsJsonAsync($"/api/v1/equipment-profiles/{Id(profile)}/approve",new{
            version=Version(profile),approvalReference="REF"}));
        await Read(await author.PostAsJsonAsync("/api/v1/identity/users",new{
            username="reviewer24",displayName="Reviewer",password=IdentityHarness.AdminPassword,roleId=f.H.AdminRoleId}));
        var login=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{
            username="reviewer24",password=IdentityHarness.AdminPassword}));
        using var reviewer=new HttpClient{BaseAddress=author.BaseAddress};
        reviewer.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("token").GetString());
        const string root="/api/v1/engineering/";
        var draft=await Read(await author.PostAsJsonAsync(root+"project",new{profileId=Id(profile),
            data=new{code="P24",name="Pilot",reference="PLAN",detail="Disposable software test only"}}));
        var projectId=Id(draft);
        async Task<JsonElement> Review(string kind,JsonElement record)=>await Read(await reviewer.PostAsJsonAsync(
            $"{root}{kind}/{Id(record)}/review",new{version=Version(record),reviewReference="INDEPENDENT"}));
        var project=await Review("project",draft);
        var path=$"{root}project/{projectId}/pilot-workflow";
        var change=new PilotChange(Version(project),null,"register","REF","CUSTOMER","HELP");
        var registered=await Read(await author.PostAsJsonAsync(path,change));
        var deployed=await Read(await author.PostAsJsonAsync(path,new PilotChange(Version(project),Version(registered),"deploy","REF")));
        async Task<JsonElement> Create(string kind,object data)=>await Read(await author.PostAsJsonAsync(root+kind,new{projectId,data}));
        foreach(var category in PilotEvidenceRequirements.ForIndustry("general"))
        {
            var check=await Create("checklist",new{code=category,name=category,category,reference="REPORT",
                detail="Fixture",outcome="pass",occurredAt=DateTimeOffset.UtcNow});
            await Review("checklist",check);
        }
        foreach(var category in new[]{"bench","hil","site"})
        {
            var test=await Review("test-case",await Create("test-case",new{
                code=category,name=category,category,reference="PROCEDURE",detail="Disposable case"}));
            var bytes=System.Text.Encoding.UTF8.GetBytes("Software fixture only "+category);
            var result=await Create("validation",new{code=category,name=category,category,reference="REPORT",detail="Fixture",
                outcome="pass",occurredAt=DateTimeOffset.UtcNow,evidenceSource="measured",digest=StoredEvidenceRules.Digest(bytes)});
            var route=$"{root}validation/{Id(result)}";
            var linked=await Read(await author.PostAsJsonAsync(route+"/link-test-case",
                new LinkValidationCase(Version(result),Id(test),Version(test),"ROLLBACK")));
            var attached=await Read(await author.PostAsJsonAsync(route+"/artifact",new{
                version=Version(linked),fileName="fixture.bin",base64=Convert.ToBase64String(bytes)}));
            await Review("validation",attached);
        }
        var submit=new PilotChange(Version(project),Version(deployed),"submit","PACKAGE");
        var submitted=await Read(await author.PostAsJsonAsync(path,submit));
        var approve=submit with {Version=Version(submitted),Action="approve",Reference="APPROVAL"};
        Assert.Equal(HttpStatusCode.Conflict,(await author.PostAsJsonAsync(path,approve)).StatusCode);
        await Create("component",new{code="SENSOR",name="Sensor",category="sensor",reference="DOC",detail="Late addition"});
        Assert.Equal(HttpStatusCode.Conflict,(await reviewer.PostAsJsonAsync(path,approve)).StatusCode);
        var stale=await Read(await reviewer.GetAsync(path));
        Assert.Contains(stale.GetProperty("blockers").EnumerateArray(),x=>x.GetString()=="evidence-changed");
        var returned=await Read(await reviewer.PostAsJsonAsync(path,approve with {Action="return",Reference="REVISION"}));
        var fresh=await Read(await author.PostAsJsonAsync(path,submit with {Version=Version(returned)}));
        await using var assetRead=f.H.Source.CreateCommand("SELECT version FROM assets WHERE id=@asset");
        assetRead.Parameters.AddWithValue("asset",asset);
        var assetVersion=(Guid)(await assetRead.ExecuteScalarAsync())!;
        var archived=await Read(await author.PostAsJsonAsync($"/api/v1/assets/{asset}/archive",new {version=assetVersion}));
        var frozen=await Read(await author.GetAsync(path));
        Assert.Contains(frozen.GetProperty("blockers").EnumerateArray(),x=>x.GetString()=="asset-inactive");
        Assert.Equal(HttpStatusCode.Conflict,(await reviewer.PostAsJsonAsync(path,approve with {Version=Version(fresh)})).StatusCode);
        await Read(await author.PutAsJsonAsync($"/api/v1/assets/{asset}",new {name="Pump",status="active",version=Version(archived)}));
        Assert.Equal(HttpStatusCode.Conflict,(await reviewer.PostAsJsonAsync(path,approve with {Version=Version(fresh)})).StatusCode);
        var recheck=await Read(await reviewer.PostAsJsonAsync(path,approve with {Version=Version(fresh),Action="return"}));
        fresh=await Read(await author.PostAsJsonAsync(path,submit with {Version=Version(recheck)}));
        var approved=await Read(await reviewer.PostAsJsonAsync(path,approve with {Version=Version(fresh)}));
        var detail=await Read(await author.GetAsync(path));
        Assert.Equal("documented",detail.GetProperty("state").GetString());
        Assert.Equal("not-established-by-workflow",detail.GetProperty("physicalAcceptance").GetString());
        var oem=$"/api/v1/equipment-profiles/{Id(profile)}/oem";
        var config=new OemChange(detail.GetProperty("profileRevision").GetGuid(),null,"save","Manual",
            [new OemField("range","Range","number","1.5","V")],[]);
        var pendingOem=await Read(await author.PostAsJsonAsync(oem,config));
        Assert.Empty((await Read(await author.GetAsync(path))).GetProperty("blockers").EnumerateArray());
        await Read(await reviewer.PostAsJsonAsync(oem,new OemChange(config.ProfileRevision,Version(pendingOem),"approve","Review")));
        var updated=await Read(await author.GetAsync(path));
        Assert.Contains(updated.GetProperty("blockers").EnumerateArray(),x=>x.GetString()=="evidence-changed");
        var reopened=await Read(await author.PostAsJsonAsync(path,approve with{Action="reopen",Version=Version(approved)}));
        var resubmitted=await Read(await author.PostAsJsonAsync(path,submit with {Version=Version(reopened)}));
        // Model storage damage in this test's disposable database. Leave all record
        // versions and declared digests unchanged so only a payload rehash catches it.
        await using(var damage=f.H.Source.CreateCommand("""
            ALTER TABLE stored_evidence_artifacts DISABLE TRIGGER stored_evidence_guard;
            UPDATE stored_evidence_artifacts SET payload='corrupted'::bytea;
            ALTER TABLE stored_evidence_artifacts ENABLE TRIGGER stored_evidence_guard;
            """))
            Assert.Equal(3,await damage.ExecuteNonQueryAsync());
        var review=approve with {Version=Version(resubmitted)};
        Assert.Equal(HttpStatusCode.Conflict,(await reviewer.PostAsJsonAsync(path,review)).StatusCode);
        var revision=await Read(await reviewer.PostAsJsonAsync(path,review with {Action="return",Reference="DAMAGED"}));
        Assert.Equal(HttpStatusCode.Conflict,(await author.PostAsJsonAsync(path,submit with {Version=Version(revision)})).StatusCode);
    }
}
