using Robotics.Application.Edge;
using Xunit;
namespace Robotics.Tests;
public sealed class RetentionRulesTests
{
    [Theory,InlineData(7),InlineData(0),InlineData(3651)]
    public void RejectUnsafeRetention(int days)=>Assert.Throws<ArgumentException>(()=>RetentionRules.Validate(days));
    [Theory,InlineData(8),InlineData(3650)]
    public void AcceptRetentionOutsideReplayWindow(int days)=>RetentionRules.Validate(days);
}
