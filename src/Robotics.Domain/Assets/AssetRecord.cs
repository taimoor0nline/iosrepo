using Robotics.Domain.Records;

namespace Robotics.Domain.Assets;

public enum AssetStatus
{
    Planned,
    Active,
    Inactive
}

// Registration metadata only: status is not machine connectivity or permission to operate.
public sealed class AssetRecord : AuditedRecord
{
    private AssetRecord() { }

    public AssetRecord(Guid id, RecordScope scope, Guid siteId, string code, string name,
        AssetStatus status, Guid actor, DateTimeOffset now) : base(id, scope, actor, now)
    {
        if (siteId == Guid.Empty)
            throw new ArgumentException("Site is required.", nameof(siteId));
        SiteId = siteId;
        Code = ValidateText(code, 64, nameof(code));
        Name = ValidateText(name, 200, nameof(name));
        Status = ValidateStatus(status);
    }

    public Guid SiteId { get; private set; }
    public Guid? LocationId { get; private set; }
    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public AssetStatus Status { get; private set; }

    public void UpdateDetails(string name, AssetStatus status, Guid actor,
        DateTimeOffset now, Guid expectedVersion)
    {
        var validatedName = ValidateText(name, 200, nameof(name));
        var validatedStatus = ValidateStatus(status);
        ValidateModification(actor, now, expectedVersion);
        Name = validatedName;
        Status = validatedStatus;
        MarkModified(actor, now);
    }

    private static string ValidateText(string value, int maxLength, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new ArgumentException($"Maximum length is {maxLength}.", parameter);
        return trimmed;
    }

    private static AssetStatus ValidateStatus(AssetStatus status) =>
        Enum.IsDefined(status) ? status : throw new ArgumentOutOfRangeException(nameof(status));
}
