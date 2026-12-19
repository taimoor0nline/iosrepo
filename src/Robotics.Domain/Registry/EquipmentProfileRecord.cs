using Robotics.Domain.Records;

namespace Robotics.Domain.Registry;

// Configuration revision reference; approval and device-specific capabilities are later gates.
public sealed class EquipmentProfileRecord : AuditedRecord
{
    private EquipmentProfileRecord() { }
    public EquipmentProfileRecord(Guid id, RecordScope scope, Guid assetId, int revision,
        string name, Guid actor, DateTimeOffset now) : base(id, scope, actor, now)
    {
        AssetId = RegistryValidation.Id(assetId, nameof(assetId));
        Revision = revision > 0 ? revision : throw new ArgumentOutOfRangeException(nameof(revision));
        Name = RegistryValidation.Text(name, 200, nameof(name));
    }

    public Guid AssetId { get; private set; }
    public int Revision { get; private set; }
    public string Name { get; private set; } = null!;
}
