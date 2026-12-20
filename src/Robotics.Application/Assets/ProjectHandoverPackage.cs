namespace Robotics.Application.Assets;

public sealed record ProjectHandoverPackage(int SchemaVersion,string PackageKind,DateTimeOffset GeneratedAt,string Industry,
    EngineeringEntry Project,EngineeringEntry[] Records)
{
    public string PhysicalAcceptance=>"not-established-by-package";
    public string DigestMeaning=>"declared-record-digests-not-independent-artifact-verification";
}
