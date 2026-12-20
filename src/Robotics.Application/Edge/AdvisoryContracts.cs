using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Application.Email;
using Robotics.Domain.Records;
namespace Robotics.Application.Edge;

public sealed record CreateAdvisoryRule(Guid ChannelId,string Name,string Direction,double Threshold,string Severity);
public sealed record AdvisoryRule(Guid Id,Guid ChannelId,string ChannelCode,string SourceKind,string Unit,Guid ApprovedRevision,string Name,
    string Direction,double Threshold,string Severity,string Lifecycle,bool Triggered,DateTimeOffset? LastObservedAt,Guid CreatedBy,DateTimeOffset CreatedAt,
    Guid UpdatedBy,DateTimeOffset UpdatedAt,Guid Version):IDirectoryEntry;
public sealed record AdvisoryEvent(Guid Id,Guid RuleId,Guid ObservationId,string Name,string ChannelCode,string SourceKind,string Unit,
    string Severity,string Direction,double Threshold,double Value,DateTimeOffset ObservedAt,string Status,Guid? CreatedBy,DateTimeOffset CreatedAt,
    Guid? UpdatedBy,DateTimeOffset UpdatedAt,Guid Version,string? Acknowledgment,DateTimeOffset? AcknowledgedAt);
public sealed record AcknowledgeAdvisory(Guid Version,string Note);
public sealed record RetireAdvisory(Guid Version);
public static class AdvisoryRules
{
    public static CreateAdvisoryRule Validate(CreateAdvisoryRule r){
      if(r.ChannelId==Guid.Empty||r.Direction is not ("above" or "below")||!double.IsFinite(r.Threshold)||r.Severity is not ("notice" or "warning"))
        throw new ArgumentException("Channel, finite threshold, direction and advisory severity are required.");
      return r with {Name=IdentityRules.Name(r.Name)};
    }
    public static bool IsFreshGood(string quality,DateTimeOffset observed,DateTimeOffset received)=>
        quality=="good"&&observed>=received.AddMinutes(-5)&&observed<=received;
}
public interface IAdvisoryMonitoring
{
    Task<PageResult<AdvisoryRule>> RulesAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct);
    Task<PageResult<AdvisoryEvent>> EventsAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct);
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateAdvisoryRule r,CancellationToken ct);
    Task<SavedIdentity> RetireAsync(SessionPrincipal actor,Guid id,RetireAdvisory r,CancellationToken ct);
    Task<SavedIdentity> AcknowledgeAsync(SessionPrincipal actor,Guid id,AcknowledgeAdvisory r,CancellationToken ct);
    Task<EmailReceipt> NotifySelfAsync(SessionPrincipal actor,Guid id,CancellationToken ct);
}
