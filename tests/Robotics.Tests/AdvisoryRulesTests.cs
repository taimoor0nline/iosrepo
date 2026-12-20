using Robotics.Application.Edge;
using Xunit;
namespace Robotics.Tests;
public sealed class AdvisoryRulesTests
{
    [Fact] public void StaleFutureAndBadQualityAreNeverEligible()
    {
        var now=DateTimeOffset.UtcNow;
        Assert.True(AdvisoryRules.IsFreshGood("good",now.AddMinutes(-1),now));
        Assert.False(AdvisoryRules.IsFreshGood("good",now.AddMinutes(-6),now));
        Assert.False(AdvisoryRules.IsFreshGood("good",now.AddSeconds(1),now));
        Assert.False(AdvisoryRules.IsFreshGood("bad",now,now));
        Assert.False(AdvisoryRules.IsFreshGood("uncertain",now,now));
    }
    [Fact] public void NonFiniteThresholdAndSafetySeverityNotAllowed()
    {
        var r=new CreateAdvisoryRule(Guid.NewGuid(),"Temperature","above",80,"warning");
        Assert.Equal(r,AdvisoryRules.Validate(r));
        Assert.Throws<ArgumentException>(()=>AdvisoryRules.Validate(r with {Threshold=double.NaN}));
        Assert.Throws<ArgumentException>(()=>AdvisoryRules.Validate(r with {Severity="safety"}));
    }
}
