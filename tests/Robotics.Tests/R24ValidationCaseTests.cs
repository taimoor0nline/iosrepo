using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Robotics.Application.Assets;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R24ValidationCaseTests
{
    [Fact]
    public async Task Independent_review_and_immutable_case_link_require_compatible_revision_and_verified_bytes()
    {
        await using var f=await Fixture.CreateAsync();
        var asset=await f.Asset(await f.Site("VCASE"),"VCASE");
        var profile=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new{assetId=asset,revision=1,name="Fixture",manufacturer="Maker",model="M",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+profileId+"/approve",new{version=profile.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
        var project=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project",new{profileId,data=new{code="VCASE",name="Fixture plan",reference="PLAN",detail="Fixture"}}));
        var projectId=project.GetProperty("id").GetGuid();
        var draft=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/test-case",new{projectId,data=new{code="VC-01",name="Link loss fixture",category="sil",reference="PROCEDURE",detail="Expected loss is visible and no output is emitted"}}));
        var caseId=draft.GetProperty("id").GetGuid();var casePath="/api/v1/engineering/test-case/"+caseId;
        var review=new{version=draft.GetProperty("version").GetGuid(),reviewReference="SEPARATE-REVIEW"};
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(casePath+"/review",review)).StatusCode);
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/identity/users",new{username="case-reviewer",displayName="Independent reviewer",password=IdentityHarness.AdminPassword,roleId=f.H.AdminRoleId}));
        var login=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="case-reviewer",password=IdentityHarness.AdminPassword}));
        using var reviewer=new HttpClient{BaseAddress=f.H.Client.BaseAddress};
        reviewer.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("token").GetString());
        var plan=await Read(await reviewer.PostAsJsonAsync(casePath+"/review",review));
        var reportPath="/api/v1/engineering/project/"+projectId+"/pilot-evidence";
        var pendingCoverage=(await Read(await f.H.Client.GetAsync(reportPath))).GetProperty("caseCoverage").EnumerateArray().Single();
        Assert.Equal("sil",pendingCoverage.GetProperty("category").GetString());
        Assert.Equal(1,pendingCoverage.GetProperty("reviewedWithoutResult").GetInt64());
        Assert.Equal(0,pendingCoverage.GetProperty("reviewedPassOnly").GetInt64());
        var bytes=Enumerable.Repeat((byte)43,65536).ToArray();
        var input=new{code="VC-E",name="Fixture result",category="sil",reference="REPORT",detail="Reported test",outcome="pass",evidenceSource="fixture",digest=StoredEvidenceRules.Digest(bytes),occurredAt=DateTimeOffset.UtcNow};
        var result=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/validation",new{projectId,data=input}));
        var path="/api/v1/engineering/validation/"+result.GetProperty("id").GetGuid();
        var link=new LinkValidationCase(result.GetProperty("version").GetGuid(),caseId,plan.GetProperty("version").GetGuid(),"NOT-EXECUTED-ROLLBACK-PLAN");
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.PostAsJsonAsync(path+"/link-test-case",link)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(path+"/link-test-case",link with{TestCaseVersion=Guid.NewGuid()})).StatusCode);
        var linked=await Read(await f.H.Client.PostAsJsonAsync(path+"/link-test-case",link));
        var linkedVersion=linked.GetProperty("version").GetGuid();
        var view=await Read(await f.H.Client.GetAsync(path));
        Assert.Equal(caseId,view.GetProperty("testCaseId").GetGuid());
        Assert.Equal("VC-01",view.GetProperty("testCaseCode").GetString());
        Assert.Equal(link.RollbackReference,view.GetProperty("rollbackReference").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PutAsJsonAsync(path,new{version=linkedVersion,data=input})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await reviewer.PostAsJsonAsync(path+"/review",new{version=linkedVersion,reviewReference="REVIEW"})).StatusCode);
        var attached=await Read(await f.H.Client.PostAsJsonAsync(path+"/artifact",new{version=linkedVersion,fileName="fixture.bin",base64=Convert.ToBase64String(bytes)}));
        var finalReview=new{version=attached.GetProperty("version").GetGuid(),reviewReference="REVIEW"};
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(path+"/review",finalReview)).StatusCode);
        await Read(await reviewer.PostAsJsonAsync(path+"/review",finalReview));
        var coverage=(await Read(await f.H.Client.GetAsync(reportPath))).GetProperty("caseCoverage").EnumerateArray().Single();
        Assert.Equal(0,coverage.GetProperty("reviewedWithoutResult").GetInt64());
        Assert.Equal(1,coverage.GetProperty("reviewedPassOnly").GetInt64());
        Assert.Equal(0,coverage.GetProperty("reviewedOther").GetInt64());
        var evidence=await Read(await f.H.Client.GetAsync(path+"/artifact/download"));
        Assert.Equal(bytes,Convert.FromBase64String(evidence.GetProperty("base64").GetString()!));
        // An adverse reviewed outcome on the exact same case takes precedence.
        // A fixture may not masquerade as physical HIL evidence.
        var invalid=await f.H.Client.PostAsJsonAsync("/api/v1/engineering/validation",new{projectId,data=new{
            input.code,input.name,input.reference,input.detail,category="hil",input.outcome,input.evidenceSource,input.digest,input.occurredAt}});
        Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
        var blocked=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/validation",new{projectId,data=new{
            code="VC-BLOCK",name="Blocked follow-up",reference="DISPOSITION",detail="Not executed",category="sil",
            outcome="blocked",evidenceSource="not-executed",digest=new string('b',64),occurredAt=DateTimeOffset.UtcNow}}));
        var blockedPath="/api/v1/engineering/validation/"+blocked.GetProperty("id").GetGuid();
        var blockade=await Read(await f.H.Client.PostAsJsonAsync(blockedPath+"/link-test-case",
            new LinkValidationCase(blocked.GetProperty("version").GetGuid(),caseId,plan.GetProperty("version").GetGuid(),"NOT-EXECUTED")));
        await Read(await reviewer.PostAsJsonAsync(blockedPath+"/review",new{version=blockade.GetProperty("version").GetGuid(),reviewReference="REVIEW-BLOCK"}));
        var blockedReport=await Read(await f.H.Client.GetAsync(reportPath));
        var adverse=blockedReport.GetProperty("caseCoverage").EnumerateArray().Single();
        Assert.Equal(0,adverse.GetProperty("reviewedPassOnly").GetInt64());
        Assert.Equal(1,adverse.GetProperty("reviewedOther").GetInt64());
        Assert.Equal("not-established-by-report",blockedReport.GetProperty("physicalAcceptance").GetString());
        await Read(await f.H.Client.PostAsJsonAsync(casePath+"/retire",new{version=plan.GetProperty("version").GetGuid()}));
        var retiredCoverage=(await Read(await f.H.Client.GetAsync(reportPath))).GetProperty("caseCoverage").EnumerateArray().Single();
        Assert.Equal(1,retiredCoverage.GetProperty("retired").GetInt64());
        Assert.Equal(0,retiredCoverage.GetProperty("reviewedPassOnly").GetInt64());
        Assert.Equal(0,retiredCoverage.GetProperty("reviewedOther").GetInt64());
        var pkg=await Read(await f.H.Client.GetAsync("/api/v1/engineering/project/"+projectId+"/handover-package"));
        Assert.Contains(pkg.GetProperty("records").EnumerateArray(),v=>v.GetProperty("id").GetGuid()==caseId);
        Assert.Equal("not-established-by-package",pkg.GetProperty("physicalAcceptance").GetString());
    }
}
