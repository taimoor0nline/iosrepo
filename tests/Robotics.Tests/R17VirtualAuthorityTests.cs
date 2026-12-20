using Robotics.Application.Assets;
using Xunit;

namespace Robotics.Tests;
public sealed class R17VirtualAuthorityTests
{
    [Theory]
    [InlineData("handover","rejected-not-holder")]
    [InlineData("duplicate-and-stale","rejected-duplicate-or-out-of-order")]
    [InlineData("lease-expiry","rejected-no-lease")]
    [InlineData("link-loss","rejected-fault")]
    [InlineData("local-authority-withdrawal","rejected-fault")]
    public void Virtual_scenarios_rehearse_rejection_without_any_device_output(string scenario,string decision)
    {
        var result=VirtualAuthorityRehearsal.Run(scenario);
        Assert.True(result.Passed);
        Assert.All(result.Steps,s=>Assert.Equal(s.Expected,s.Actual));
        Assert.Contains(result.Steps,s=>s.Actual==decision);
        Assert.Equal(result.Steps,VirtualAuthorityRehearsal.Run(scenario).Steps);
    }
    [Fact]
    public void Arbitrary_physical_device_or_scenario_is_not_a_supported_input()
    {
        Assert.Throws<ArgumentException>(()=>VirtualAuthorityRehearsal.Run("plc-command"));
    }
}
