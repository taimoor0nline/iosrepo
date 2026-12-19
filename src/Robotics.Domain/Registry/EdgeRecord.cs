using Robotics.Domain.Records;

namespace Robotics.Domain.Registry;

// Inventory reference only. Enrollment, connection and device identity are R06.
public sealed class EdgeRecord : AuditedRecord
{
    private EdgeRecord() { }
    public EdgeRecord(Guid id, RecordScope scope, Guid siteId, string code, string name,
        Guid actor, DateTimeOffset now) : base(id, scope, actor, now)
    {
        SiteId = RegistryValidation.Id(siteId, nameof(siteId));
        Code = RegistryValidation.Text(code, 64, nameof(code));
        Name = RegistryValidation.Text(name, 200, nameof(name));
    }

    public Guid SiteId { get; private set; }
    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;

    public void Rename(string name, Guid actor, DateTimeOffset now, Guid expectedVersion)
    {
        var validated = RegistryValidation.Text(name, 200, nameof(name));
        ValidateModification(actor, now, expectedVersion);
        Name = validated;
        MarkModified(actor, now);
    }
}
