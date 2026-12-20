using Robotics.Application.Assets;
using Xunit;
namespace Robotics.Tests;
public sealed class EngineeringRulesTests
{
    private static EngineeringInput Input=>new("COMP-01","Controller","Drawing 01","Documented scope",null,null,null,null,null,null);
    [Fact] public void BomRequiresPositiveQuantityAndUnit()
    {
        Assert.Throws<ArgumentException>(()=>EngineeringRules.Validate("bom",Input,DateTimeOffset.UtcNow));
        Assert.Equal(2.5m,EngineeringRules.Validate("bom",Input with {Quantity=2.5m,Unit="ea"},DateTimeOffset.UtcNow).Quantity);
    }
    [Fact] public void ValidationRequiresExplicitEvidenceCategoryOutcomeAndDigest()
    {
        var now=DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentException>(()=>EngineeringRules.Validate("validation",Input,now));
        var row=EngineeringRules.Validate("validation",Input with {Category="sil",Outcome="blocked",OccurredAt=now,Digest=new string('A',64)},now);
        Assert.Equal("sil",row.Category);Assert.Equal("blocked",row.Outcome);Assert.Equal(new string('a',64),row.Digest);
        Assert.Throws<ArgumentException>(()=>EngineeringRules.Validate("validation",row with {Category="simulated-bench"},now));
    }
}
