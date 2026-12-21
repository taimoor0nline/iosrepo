using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Assets;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT23PilotWorkflowTests
{
    [Fact]
    public void Evidence_requires_all_physical_case_categories_and_rejects_stale_or_adverse_results()
    {
        var gates=PilotEvidenceRequirements.ForIndustry("general").Select(c=>new PilotGate(c,1,0,0,0)).ToArray();
        var coverage=new[]{"bench","hil","site"}.Select(c=>new PilotCaseCoverage(c,0,0,0,1,0)).ToArray();
        var report=new PilotEvidenceReport(1,"pilot-documentation-evidence",DateTimeOffset.UtcNow,Guid.NewGuid(),
            "P","reviewed","general",Guid.NewGuid(),Guid.NewGuid(),"approved",Guid.NewGuid(),gates,[],coverage);
        Assert.Empty(PilotRules.Blockers(report,true,true,false));
        Assert.Contains("case:site",PilotRules.Blockers(report with {CaseCoverage=coverage[..2]},true,true,false));
        Assert.Contains("checklist:inspection",PilotRules.Blockers(report with {Gates=gates[1..]},true,true,false));
        Assert.Contains("case:bench",PilotRules.Blockers(report with {CaseCoverage=[coverage[0] with {ReviewedOther=1}]},true,true,false));
        Assert.Contains("adverse-evidence",PilotRules.Blockers(report with {
            ValidationGroups=[new("site","measured","draft","fail",1)]},true,true,false));
        Assert.Contains("unverified-evidence",PilotRules.Blockers(report,true,false,false));
        Assert.Contains("evidence-changed",PilotRules.Blockers(report,true,true,true));
        Assert.Contains("profile-approval",PilotRules.Blockers(report,false,true,false));
    }

    [Fact]
    public async Task Registration_and_support_are_scoped_versioned_and_cannot_skip_review()
    {
        await using var fixture=await Fixture.CreateAsync();
        var h=fixture.H;
        var asset=await fixture.Asset(await fixture.Site("PILOTFLOW"),"PF");
        var profile=await Read(await h.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new{
            assetId=asset,revision=1,name="Pump",manufacturer="Fixture",model="M",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        await Read(await h.Client.PostAsJsonAsync($"/api/v1/equipment-profiles/{profileId}/approve",new{
            version=profile.GetProperty("version").GetGuid(),approvalReference="REF"}));
        const string root="/api/v1/engineering/";
        var project=await Read(await h.Client.PostAsJsonAsync(root+"project",new{
            profileId,data=new{code="PF",name="Pilot",reference="PLAN",detail="Disposable fixture"}}));
        var id=project.GetProperty("id").GetGuid();
        var projectVersion=project.GetProperty("version").GetGuid();
        var path=$"{root}project/{id}/pilot-workflow";
        Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(path)).StatusCode);
        var initial=await Read(await h.Client.GetAsync(path));
        Assert.Equal("unregistered",initial.GetProperty("state").GetString());
        var register=new PilotChange(projectVersion,null,"register","REF","CUSTOMER","HELP");
        Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.PostAsJsonAsync(path,register with{SupportReference=""})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(path,register with{ProjectVersion=Guid.NewGuid()})).StatusCode);
        var saved=await Read(await h.Client.PostAsJsonAsync(path,register));
        Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(path,register)).StatusCode);
        var change=new PilotChange(projectVersion,saved.GetProperty("version").GetGuid(),"deploy","DEPLOY");
        Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(path,change)).StatusCode);
        var reviewed=await Read(await h.Client.PostAsJsonAsync(root+"project/"+id+"/review",new{version=projectVersion,reviewReference="PLAN-REVIEW"}));
        projectVersion=reviewed.GetProperty("version").GetGuid();
        var deployed=await Read(await h.Client.PostAsJsonAsync(path,change with {ProjectVersion=projectVersion}));
        var submit=new PilotChange(projectVersion,deployed.GetProperty("version").GetGuid(),"submit","SUBMIT");
        Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync(path,submit)).StatusCode);
        var support=await Read(await h.Client.PostAsJsonAsync(path,submit with {Action="support",Reference="CASE-123"}));
        var resolve=new PilotChange(projectVersion,support.GetProperty("version").GetGuid(),"resolve","RESOLUTION");
        var races=await Task.WhenAll(h.Client.PostAsJsonAsync(path,resolve),h.Client.PostAsJsonAsync(path,resolve));
        Assert.Single(races,x=>x.StatusCode==HttpStatusCode.OK);
        Assert.Single(races,x=>x.StatusCode==HttpStatusCode.Conflict);
        var current=await Read(await h.Client.GetAsync(path));
        Assert.Equal("deployed",current.GetProperty("state").GetString());
        Assert.Equal("CUSTOMER",current.GetProperty("customerReference").GetString());
        Assert.Equal(4,current.GetProperty("history").GetArrayLength());
        Assert.Equal("resolve",current.GetProperty("history")[0].GetProperty("action").GetString());
        Assert.Equal("not-established-by-workflow",current.GetProperty("physicalAcceptance").GetString());
        foreach(var sql in new[]{"UPDATE pilot_transitions SET reference='modified' WHERE project_id=@id",
                                 "DELETE FROM pilot_transitions WHERE project_id=@id"})
        {
            await using var tamper=h.Source.CreateCommand(sql);
            tamper.Parameters.AddWithValue("id",id);
            var error=await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>tamper.ExecuteNonQueryAsync());
            Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation,error.SqlState);
        }
        await new Robotics.Infrastructure.Identity.PostgresLocalIdentity(h.Source,TimeProvider.System)
            .ProvisionAsync(new(h.Scope.OrganizationId,Guid.NewGuid()),"Organization","Other","outsider","Outside admin",IdentityHarness.AdminPassword);
        var login=await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="outsider",password=IdentityHarness.AdminPassword}));
        using var other=new HttpClient{BaseAddress=h.Client.BaseAddress};
        other.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsJsonAsync(path,register)).StatusCode);
    }
}
