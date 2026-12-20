using System.Text;
using Robotics.Application.Assets;
using Xunit;
namespace Robotics.Tests;
public sealed class UrdfParserTests
{
    private static string Base64(string xml)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));
    [Fact] public void ValidTreeWithJointLimitsAndDigest()
    {
        var result=UrdfParser.Parse(Base64("<robot name='arm'><link name='base'/><link name='arm'/><joint name='j' type='revolute'><parent link='base'/><child link='arm'/><limit lower='-1' upper='1' effort='2' velocity='3'/></joint></robot>"));
        Assert.Equal("base",result.RootLink);Assert.Equal("arm",result.Joints[0].Child);Assert.Equal(64,result.Sha256.Length);
    }
    [Theory]
    [InlineData("<!DOCTYPE robot [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><robot name='&x;'><link name='a'/></robot>")]
    [InlineData("<robot name='a'><link name='one'/><link name='two'/></robot>")]
    [InlineData("<robot name='a'><link name='one'/><link name='two'/><joint name='j' type='revolute'><parent link='one'/><child link='two'/><limit lower='NaN' upper='1' effort='2' velocity='3'/></joint></robot>")]
    public void RejectsInvalidOrExternalXml(string xml)=>Assert.Throws<ArgumentException>(()=>UrdfParser.Parse(Base64(xml)));
}
