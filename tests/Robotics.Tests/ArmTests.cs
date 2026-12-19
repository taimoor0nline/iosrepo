using Robotics.Api;
using Xunit;

public class ArmTests
{
    [Fact] public void ValidArm() => Assert.True(new ArmRequest(1, 1, 0, 0).IsValid());
    [Fact] public void InvalidLength() => Assert.False(new ArmRequest(0, 1, 0, 0).IsValid());
    [Fact] public void InvalidAngle() => Assert.False(new ArmRequest(1, 1, double.NaN, 0).IsValid());
}
