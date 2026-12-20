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
        var row=EngineeringRules.Validate("validation",Input with {Category="sil",Outcome="blocked",OccurredAt=now,Digest=new string('A',64),EvidenceSource="not-executed"},now);
        Assert.Equal("sil",row.Category);Assert.Equal("blocked",row.Outcome);Assert.Equal(new string('a',64),row.Digest);
        Assert.Throws<ArgumentException>(()=>EngineeringRules.Validate("validation",row with {Category="simulated-bench"},now));
    }
    [Fact] public void SimulatedEvidenceCannotBecomePhysicalPass()
    {
        var now=DateTimeOffset.UtcNow;
        var input=Input with {Category="bench",Outcome="pass",OccurredAt=now,Digest=new string('a',64),EvidenceSource="fixture"};
        Assert.Throws<ArgumentException>(()=>EngineeringRules.Validate("validation",input,now));
        Assert.Throws<ArgumentException>(()=>EngineeringRules.Validate("validation",input with {EvidenceSource="not-executed"},now));
        Assert.Equal("measured",EngineeringRules.Validate("validation",input with {EvidenceSource="measured"},now).EvidenceSource);
        Assert.Equal("not-executed",EngineeringRules.Validate("validation",input with {Outcome="blocked",EvidenceSource="not-executed"},now).EvidenceSource);
    }
}
