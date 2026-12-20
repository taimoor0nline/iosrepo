using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R15PilotEvidenceTests
{
    [Fact]
    public async Task Pilot_report_counts_only_current_project_revision_and_distinguishes_reported_sources()
    {
        await using var f=await Fixture.CreateAsync();
        var asset=await f.Asset(await f.Site("PILOT-SITE"),"PILOT-ASSET");
        var profile=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new{assetId=asset,revision=1,name="Pilot fixture",manufacturer="Fixture maker",model="Model",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+profileId+"/approve",new{version=profile.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
        var project=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project",new{profileId,data=new{code="PILOT",name="Pilot project",reference="PLAN",detail="Documentation fixture",category="mining"}}));
        var projectId=project.GetProperty("id").GetGuid();
        var check=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/checklist",new{projectId,data=new{code="CHECK",name="Inspection",reference="DOC",detail="Reported fixture review",category="inspection",outcome="pass",occurredAt=DateTimeOffset.UtcNow}}));
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/checklist/"+check.GetProperty("id").GetGuid()+"/review",new{version=check.GetProperty("version").GetGuid(),reviewReference="REV"}));
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/validation",new{projectId,data=new{code="SIL",name="Virtual",reference="LAB",detail="Fixture only",category="sil",outcome="pass",occurredAt=DateTimeOffset.UtcNow,evidenceSource="fixture",digest=new string('a',64)}}));
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/validation",new{projectId,data=new{code="SITE",name="Site result",reference="DECLARED",detail="Reported evidence",category="site",outcome="blocked",occurredAt=DateTimeOffset.UtcNow,evidenceSource="not-executed",digest=new string('b',64)}}));
        var hazard=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/checklist",new{projectId,data=new{code="RISK",name="Hazard review",reference="RISK-FIXTURE",detail="Document review fixture",category="hazard-assessment",outcome="blocked",occurredAt=DateTimeOffset.UtcNow}}));
        var hazardPath="/api/v1/engineering/checklist/"+hazard.GetProperty("id").GetGuid()+"/review";
        var review=new{version=hazard.GetProperty("version").GetGuid(),reviewReference="SEPARATE-REVIEW"};
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(hazardPath,review)).StatusCode);
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/identity/users",new{username="independent-reviewer",displayName="Review administrator",password=IdentityHarness.AdminPassword,roleId=f.H.AdminRoleId}));
        var login=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="independent-reviewer",password=IdentityHarness.AdminPassword}));
        using var reviewer=new HttpClient{BaseAddress=f.H.Client.BaseAddress};
        reviewer.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("token").GetString());
        await Read(await reviewer.PostAsJsonAsync(hazardPath,review));
        var runPath="/api/v1/engineering/project/"+projectId+"/run-rehearsal";
        var rehearsal=new{version=project.GetProperty("version").GetGuid(),scenario="link-loss",code="REHEARSAL",name="Virtual link loss"};
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.PostAsJsonAsync(runPath,rehearsal)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(runPath,new{version=Guid.NewGuid(),rehearsal.scenario,rehearsal.code,rehearsal.name})).StatusCode);
        var execution=await Read(await f.H.Client.PostAsJsonAsync(runPath,rehearsal));
        Assert.True(execution.GetProperty("result").GetProperty("passed").GetBoolean());
        var validationPath="/api/v1/engineering/validation/"+execution.GetProperty("id").GetGuid();
        var validation=await Read(await f.H.Client.GetAsync(validationPath));
        Assert.Equal("fixture",validation.GetProperty("evidenceSource").GetString());
        Assert.Equal("sil",validation.GetProperty("category").GetString());
        Assert.True(validation.GetProperty("importedResult").GetBoolean());
        Assert.Equal("draft",validation.GetProperty("lifecycle").GetString());
        var evidence=await Read(await f.H.Client.GetAsync(validationPath+"/artifact/download"));
        var evidenceBytes=Convert.FromBase64String(evidence.GetProperty("base64").GetString()!);
        using var evidenceDocument=JsonDocument.Parse(evidenceBytes);
        Assert.Equal("virtual-authority-rehearsal",evidenceDocument.RootElement.GetProperty("reportKind").GetString());
        Assert.Equal(projectId,evidenceDocument.RootElement.GetProperty("projectId").GetGuid());
        Assert.Equal("fixture",evidenceDocument.RootElement.GetProperty("evidenceSource").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(runPath,rehearsal)).StatusCode);
        var path="/api/v1/engineering/project/"+projectId+"/pilot-evidence";
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.GetAsync("/api/v1/engineering/project/"+Guid.NewGuid()+"/pilot-evidence")).StatusCode);
        var report=await Read(await f.H.Client.GetAsync(path));
        Assert.Equal("not-established-by-report",report.GetProperty("physicalAcceptance").GetString());
        Assert.Equal(approved.GetProperty("version").GetGuid(),report.GetProperty("profileRevision").GetGuid());
        Assert.Equal("mining",report.GetProperty("industry").GetString());
        var gates=report.GetProperty("gates").EnumerateArray().ToArray();
        Assert.Contains(gates,x=>x.GetProperty("category").GetString()=="hydraulic-isolation-review");
        Assert.DoesNotContain(gates,x=>x.GetProperty("category").GetString()=="hazardous-area-review");
        Assert.Equal(1,gates.Single(x=>x.GetProperty("category").GetString()=="inspection").GetProperty("reviewedPass").GetInt32());
        Assert.Equal(0,gates.Single(x=>x.GetProperty("category").GetString()=="installation").GetProperty("reviewedPass").GetInt32());
        Assert.Equal(1,gates.Single(x=>x.GetProperty("category").GetString()=="hazard-assessment").GetProperty("reviewedOther").GetInt32());
        Assert.Equal(0,gates.Single(x=>x.GetProperty("category").GetString()=="hazard-assessment").GetProperty("reviewedPass").GetInt32());
        Assert.Contains(report.GetProperty("validationGroups").EnumerateArray(),x=>x.GetProperty("evidenceSource").GetString()=="fixture");
        Assert.Contains(report.GetProperty("validationGroups").EnumerateArray(),x=>x.GetProperty("evidenceSource").GetString()=="not-executed");
        var packagePath="/api/v1/engineering/project/"+projectId+"/handover-package";
        var package=await Read(await f.H.Client.GetAsync(packagePath));
        Assert.Equal("mining",package.GetProperty("industry").GetString());
        Assert.Equal("not-established-by-package",package.GetProperty("physicalAcceptance").GetString());
        Assert.Equal(projectId,package.GetProperty("project").GetProperty("id").GetGuid());
        Assert.Contains(package.GetProperty("records").EnumerateArray(),x=>x.GetProperty("code").GetString()=="REHEARSAL");
        Assert.All(package.GetProperty("records").EnumerateArray(),x=>Assert.Equal(projectId,x.GetProperty("projectId").GetGuid()));
        var provision=new Robotics.Infrastructure.Identity.PostgresLocalIdentity(f.H.Source,TimeProvider.System);
        await provision.ProvisionAsync(new(f.H.Scope.OrganizationId,Guid.NewGuid()),"Organization","Other workspace","pilot-other","Other administrator",IdentityHarness.AdminPassword);
        var otherLogin=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="pilot-other",password=IdentityHarness.AdminPassword}));
        using var other=new HttpClient{BaseAddress=f.H.Client.BaseAddress};
        other.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",otherLogin.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(packagePath)).StatusCode);
        // Bounded concurrent disposable-workspace reads; no production sizing
        // claim. Each request must preserve tenant scope under concurrency.
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        var reads=Enumerable.Range(0,16).Select(async i=>{
            using var response=await (i%2==0?f.H.Client:other).GetAsync(path);
            Assert.Equal(i%2==0?HttpStatusCode.OK:HttpStatusCode.NotFound,response.StatusCode);
            if(i%2==0)
            {
                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal(projectId,json.RootElement.GetProperty("projectId").GetGuid());
            }
        });
        await Task.WhenAll(reads);
        Console.WriteLine($"Disposable pilot report workload: 16 mixed-scope reads in {elapsed.ElapsedMilliseconds} ms.");
        Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsJsonAsync(runPath,rehearsal)).StatusCode);
    }
}
