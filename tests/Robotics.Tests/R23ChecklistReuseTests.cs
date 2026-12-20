using System.Net;
using System.Net.Http.Json;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R23ChecklistReuseTests
{
    [Fact]
    public async Task Reuse_copies_category_as_blocked_draft_and_preserves_immutable_lineage()
    {
        await using var f=await Fixture.CreateAsync();
        var asset=await f.Asset(await f.Site("REUSE-SITE"),"REUSE-ASSET");
        var profile=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new{assetId=asset,revision=1,name="Fixture",manufacturer="Maker",model="M",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+profileId+"/approve",new{version=profile.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
        async Task<System.Text.Json.JsonElement> Project(string code,string industry)=>await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project",new{profileId,data=new{code,name=code,reference="PLAN",detail="Fixture",category=industry}}));
        var source=await Project("SOURCE","mining");var target=await Project("TARGET","mining");var incompatible=await Project("OTHER","oil-gas");
        var sourceId=source.GetProperty("id").GetGuid();var targetId=target.GetProperty("id").GetGuid();
        var check=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/checklist",new{projectId=sourceId,data=new{code="SOURCE-CHK",name="Source recorded pass",reference="SOURCE-ONLY",detail="Source's own evidence",category="inspection",outcome="pass",occurredAt=DateTimeOffset.UtcNow}}));
        var checkId=check.GetProperty("id").GetGuid();
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/checklist/"+checkId+"/review",new{version=check.GetProperty("version").GetGuid(),reviewReference="SOURCE-APPROVAL"}));
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project/"+sourceId+"/review",new{version=source.GetProperty("version").GetGuid(),reviewReference="REVIEW"}));
        object Copy(System.Text.Json.JsonElement row)=>new{version=row.GetProperty("version").GetGuid(),sourceProjectId=sourceId,codePrefix="NEW",compatibilityReference="TARGET-REFERENCE"};
        var path="/api/v1/engineering/project/"+targetId+"/reuse-checklist";
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project/"+incompatible.GetProperty("id").GetGuid()+"/reuse-checklist",Copy(incompatible))).StatusCode);
        var result=await Read(await f.H.Client.PostAsJsonAsync(path,Copy(target)));
        Assert.Equal(1,result.GetProperty("copiedRecords").GetInt32());
        var records=await Read(await f.H.Client.GetAsync("/api/v1/engineering/checklist?search=NEW-001"));
        var draft=Assert.Single(records.GetProperty("items").EnumerateArray());
        Assert.Equal("blocked",draft.GetProperty("outcome").GetString());
        Assert.Equal("draft",draft.GetProperty("lifecycle").GetString());
        Assert.Equal("inspection requirement",draft.GetProperty("name").GetString());
        Assert.Equal("TARGET-REFERENCE",draft.GetProperty("reference").GetString());
        Assert.Equal(checkId,draft.GetProperty("copiedFromId").GetGuid());
        Assert.Equal(targetId,draft.GetProperty("projectId").GetGuid());
        Assert.Equal(System.Text.Json.JsonValueKind.Null,draft.GetProperty("reviewReference").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(path,Copy(target))).StatusCode);
    }
}
