using Robotics.Application.Identity;

namespace Robotics.Application.Assets;

public sealed record RecordJointCalibration(Guid Version,string Code,string Name,string JointName,string Reference,
    string EvidenceSource,decimal? Expected,decimal? Observed,decimal? Tolerance,DateTimeOffset? ObservedAt);
public sealed record JointCalibrationResult(string JointName,string Unit,decimal Expected,decimal Observed,decimal Tolerance,decimal Deviation,string Outcome);
public sealed record JointCalibrationEvidence(int SchemaVersion,string ReportKind,Guid ProjectId,Guid ProfileRevision,
    Guid ModelId,Guid ModelVersion,string ModelDigest,string EvidenceSource,string Reference,DateTimeOffset ObservedAt,JointCalibrationResult Result);
public sealed record JointCalibrationReceipt(Guid Id,Guid Version,JointCalibrationResult Result);

public static class JointCalibrationRules
{
    public static JointCalibrationResult Evaluate(UrdfStructure model,RecordJointCalibration request,DateTimeOffset now)
    {
        IdentityRules.Name(request.Reference);
        if(request.Version==Guid.Empty||request.EvidenceSource is not ("fixture" or "measured")||
            request.ObservedAt is null||request.ObservedAt>now.AddMinutes(5))
            throw new ArgumentException("Current model version, reported source and valid observation time are required.");
        var joint=model.Joints.SingleOrDefault(j=>j.Name==request.JointName);
        if(joint is null||joint.Type=="fixed")throw new ArgumentException("Select an existing moving joint.");
        // Bounded decimal input prevents overflow and avoids implicit unit conversion.
        const decimal cap=1000000m;
        if(request.Expected is not {} expected||request.Observed is not {} observed||request.Tolerance is not {} tolerance||
            expected< -cap||expected>cap||observed< -cap||observed>cap||tolerance<=0||tolerance>cap)
            throw new ArgumentException("Expected, observed and documented positive tolerance values are required within the supported numeric range.");
        var difference=Math.Abs(observed-expected);
        return new(joint.Name,joint.Type=="prismatic"?"m":"rad",expected,observed,tolerance,difference,difference<=tolerance?"pass":"fail");
    }
}
