using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
namespace Robotics.Application.Edge;
public sealed record CreateRetentionPolicy(Guid ChannelId,int RetentionDays,bool Enabled);
public sealed record EditRetentionPolicy(Guid Version,int RetentionDays,bool Enabled);
public sealed record ConfigureRetentionSchedule(Guid Version,bool ScheduleEnabled,bool EvidenceHold,string? Confirmation);
public sealed record PurgeRetention(Guid Version,string Confirmation,DateTimeOffset Cutoff);
public sealed record RetentionPreview(Guid Id,Guid Version,DateTimeOffset Cutoff,int Eligible,bool More);
public sealed record RetentionReceipt(Guid Id,Guid Version,int Purged,DateTimeOffset Cutoff);
public sealed record RetentionPolicy(Guid Id,Guid ChannelId,string ChannelCode,int RetentionDays,bool Enabled,DateTimeOffset? LastPurgeAt,long TotalPurged,
    Guid CreatedBy,DateTimeOffset CreatedAt,Guid UpdatedBy,DateTimeOffset UpdatedAt,Guid Version,
    bool ScheduleEnabled,bool EvidenceHold,DateTimeOffset? LastScheduledAt,DateTimeOffset? NextScheduledAt):IDirectoryEntry;
public static class RetentionRules
{
    public const int BatchLimit=10000;
    public static void Validate(int days){
        if(days is <8 or >3650)throw new ArgumentException("Retention must be between 8 and 3650 days, outside the replay window.");
    }
}
public interface ITelemetryRetention
{
    Task<PageResult<RetentionPolicy>> ListAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct);
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateRetentionPolicy r,CancellationToken ct);
    Task<SavedIdentity> EditAsync(SessionPrincipal actor,Guid id,EditRetentionPolicy r,CancellationToken ct);
    Task<SavedIdentity> ConfigureScheduleAsync(SessionPrincipal actor,Guid id,ConfigureRetentionSchedule r,CancellationToken ct);
    Task<RetentionPreview> PreviewAsync(RecordScope scope,Guid id,CancellationToken ct);
    Task<RetentionReceipt> PurgeAsync(SessionPrincipal actor,Guid id,PurgeRetention r,CancellationToken ct);
}
