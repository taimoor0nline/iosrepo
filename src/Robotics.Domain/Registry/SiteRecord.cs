using Robotics.Domain.Records;

namespace Robotics.Domain.Registry;

public sealed class SiteRecord : AuditedRecord
{
    private SiteRecord() { }
    public SiteRecord(Guid id, RecordScope scope, string code, string name, Guid actor, DateTimeOffset now)
        : base(id, scope, actor, now)
    {
        Code = RegistryValidation.Text(code, 64, nameof(code));
        Name = RegistryValidation.Text(name, 200, nameof(name));
    }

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
