using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Robotics.Application.Assets;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R21CalibrationTests
{
    [Fact]
    public async Task Reviewed_model_joint_calibration_keeps_digest_and_reported_provenance()
    {
        await using var f=await Fixture.CreateAsync();
        var asset=await f.Asset(await f.Site("CAL-SITE"),"CAL-ASSET");
        var profile=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new{assetId=asset,revision=1,name="Fixture",manufacturer="Maker",model="M",documentReference="DOC"}));
        var profileId=profile.GetProperty("id").GetGuid();
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+profileId+"/approve",new{version=profile.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
        var project=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/project",new{profileId,data=new{code="CAL",name="Calibration fixture",reference="DOC",detail="Fixture"}}));
        var projectId=project.GetProperty("id").GetGuid();
        var base64=Convert.ToBase64String(Encoding.UTF8.GetBytes("<robot name='arm'><link name='base'/><link name='arm'/><joint name='j' type='revolute'><parent link='base'/><child link='arm'/><limit lower='-1' upper='1' effort='2' velocity='3'/></joint></robot>"));
        var structure=UrdfParser.Parse(base64);
        var model=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/robot-model",new{projectId,data=new{code="MODEL",name="Fixture arm",reference="URDF",detail="Fixture",category="arm",digest=structure.Sha256}}));
        var modelId=model.GetProperty("id").GetGuid();
        var attached=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/robot-models/"+modelId+"/structure",new{version=model.GetProperty("version").GetGuid(),base64}));
        var path="/api/v1/engineering/robot-model/"+modelId+"/record-calibration";
        RecordJointCalibration Request(Guid version,string joint="j",string source="fixture")=>new(version,"CAL-1","Joint fixture",joint,"LAB-REF",source,0m,0.03m,0.02m,DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(path,Request(attached.GetProperty("version").GetGuid()))).StatusCode);
        var reviewed=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/engineering/robot-model/"+modelId+"/review",new{version=attached.GetProperty("version").GetGuid(),reviewReference="REVIEW"}));
        var req=Request(reviewed.GetProperty("version").GetGuid());
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.PostAsJsonAsync(path,req)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(path,req with {JointName="unknown"})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(path,req with {Tolerance=0})).StatusCode);
        var saved=await Read(await f.H.Client.PostAsJsonAsync(path,req));
        Assert.Equal("fail",saved.GetProperty("result").GetProperty("outcome").GetString());
        Assert.Equal("rad",saved.GetProperty("result").GetProperty("unit").GetString());
        var evidencePath="/api/v1/engineering/validation/"+saved.GetProperty("id").GetGuid();
        var record=await Read(await f.H.Client.GetAsync(evidencePath));
        Assert.Equal("fixture",record.GetProperty("evidenceSource").GetString());
        Assert.Equal("sil",record.GetProperty("category").GetString());
        Assert.True(record.GetProperty("importedResult").GetBoolean());
        var download=await Read(await f.H.Client.GetAsync(evidencePath+"/artifact/download"));
        using var evidence=JsonDocument.Parse(Convert.FromBase64String(download.GetProperty("base64").GetString()!));
        Assert.Equal(modelId,evidence.RootElement.GetProperty("modelId").GetGuid());
        Assert.Equal(structure.Sha256,evidence.RootElement.GetProperty("modelDigest").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(path,req)).StatusCode);
    }
}
