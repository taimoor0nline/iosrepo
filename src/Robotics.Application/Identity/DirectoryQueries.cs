using Robotics.Application.Edge;
using Robotics.Application.Integrations;
using Robotics.Application.Assets;
using System.Linq.Expressions;
using Robotics.Application.Workspaces;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;

namespace Robotics.Application.Identity;

public interface IDirectoryEntry
{
    Guid Id { get; }
    Guid CreatedBy { get; }
    DateTimeOffset CreatedAt { get; }
    Guid UpdatedBy { get; }
    DateTimeOffset UpdatedAt { get; }
}

public sealed record UserDirectoryEntry(Guid Id, string Username, string DisplayName, bool Enabled,
    Guid RoleId, string RoleName, Guid CreatedBy, DateTimeOffset CreatedAt, Guid UpdatedBy,
    DateTimeOffset UpdatedAt, Guid Version, Guid[] AdditionalRoleIds, string[] AdditionalRoleNames) : IDirectoryEntry;

public sealed record RoleDirectoryEntry(Guid Id, string Name, string[] Permissions, Guid CreatedBy,
    DateTimeOffset CreatedAt, Guid UpdatedBy, DateTimeOffset UpdatedAt, Guid Version) : IDirectoryEntry;

public sealed record ActorDirectoryEntry(Guid Id, string DisplayName);

public interface IDirectoryQueries
{
    Task<IReadOnlyList<ActorDirectoryEntry>> ActorNamesAsync(RecordScope scope, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    Task<PageResult<ActorDirectoryEntry>> ActorsAsync(RecordScope scope, ListQuery query, CancellationToken ct);
    Task<PageResult<UserDirectoryEntry>> AccountsAsync(RecordScope scope, ActorKind kind, DirectoryFilters filters, CancellationToken ct);
    Task<UserDirectoryEntry?> AccountAsync(RecordScope scope, ActorKind kind, Guid id, CancellationToken ct);
    Task<PageResult<RoleDirectoryEntry>> RolesAsync(RecordScope scope, DirectoryFilters filters, CancellationToken ct);
    Task<RoleDirectoryEntry?> RoleAsync(RecordScope scope, Guid id, CancellationToken ct);
}

public sealed partial record DirectoryFilters(ListQuery Query, string? SortBy, string? Status)
{
    public IOrderedQueryable<UserDirectoryEntry> Accounts(IQueryable<UserDirectoryEntry> scoped)
    {
        var rows = Audit(scoped);
        if (Status is not null)
        {
            var enabled = Status switch
            {
                "enabled" => true,
                "disabled" => false,
                _ => throw new ArgumentException("Invalid account status.", nameof(Status))
            };
            rows = rows.Where(x => x.Enabled == enabled);
        }
        if (Query.Search?.ToLowerInvariant() is { } search)
            rows = rows.Where(x => x.Username.ToLower().Contains(search) ||
                x.DisplayName.ToLower().Contains(search) || x.RoleName.ToLower().Contains(search) ||
                x.AdditionalRoleNames.Any(role => role.ToLower().Contains(search)));
        return SortBy switch
        {
            null or "username" => Sort(rows, x => x.Username),
            "displayName" => Sort(rows, x => x.DisplayName),
            "enabled" => Sort(rows, x => x.Enabled),
            "roleId" => Sort(rows, x => x.RoleId),
            "roleName" => Sort(rows, x => x.RoleName),
            _ => SortAudit(rows)
        };
    }

    public IOrderedQueryable<RoleDirectoryEntry> Roles(IQueryable<RoleDirectoryEntry> scoped)
    {
        if (Status is not null)
            throw new ArgumentException("Roles do not support status.", nameof(Status));
        var rows = Audit(scoped);
        if (Query.Search?.ToLowerInvariant() is { } search)
            rows = rows.Where(x => x.Name.ToLower().Contains(search));
        return SortBy is null or "name" ? Sort(rows, x => x.Name) : SortAudit(rows);
    }

    public IOrderedQueryable<WorkspaceEntry> WorkspaceEntries(IQueryable<WorkspaceEntry> scoped)
    {
        if (Status is not null) throw new ArgumentException("This directory does not support status.", nameof(Status));
        var rows = Audit(scoped);
        if (Query.Search?.ToLowerInvariant() is { } search)
            rows = rows.Where(x => x.Code.ToLower().Contains(search) || x.Name.ToLower().Contains(search) ||
                (x.ParentName != null && x.ParentName.ToLower().Contains(search)));
        return SortBy switch
        {
            null or "name" => Sort(rows, x => x.Name),
            "code" => Sort(rows, x => x.Code),
            "parentName" => Sort(rows, x => x.ParentName),
            _ => SortAudit(rows)
        };
    }

    public IOrderedQueryable<EdgeEntry> Edges(IQueryable<EdgeEntry> scoped)
    {
        var rows = Audit(scoped);
        if (Status is not null)
        {
            if (Status is not ("unprovisioned" or "pending" or "expired" or "active" or "revoked"))
                throw new ArgumentException("Invalid gateway lifecycle.", nameof(Status));
            rows = rows.Where(x => x.Lifecycle == Status);
        }
        if (Query.Search?.ToLowerInvariant() is { } search)
            rows = rows.Where(x => x.Code.ToLower().Contains(search) || x.Name.ToLower().Contains(search) ||
                x.SiteName.ToLower().Contains(search));
        return SortBy switch
        {
            null or "code" => Sort(rows, x => x.Code),
            "name" => Sort(rows, x => x.Name),
            "siteName" => Sort(rows, x => x.SiteName),
            "lifecycle" => Sort(rows, x => x.Lifecycle),
            "connection" => Sort(rows, x => x.Connection),
            "lastSeenAt" => Sort(rows, x => x.LastSeenAt),
            _ => SortAudit(rows)
        };
    }

    public IOrderedQueryable<ChannelEntry> Channels(IQueryable<ChannelEntry> scoped)
    {
        var rows = Audit(scoped);
        if (Status is not null)
        {
            if (Status is not ("draft" or "approved" or "retired"))
                throw new ArgumentException("Invalid channel lifecycle.", nameof(Status));
            rows = rows.Where(x => x.Lifecycle == Status);
        }
        if (Query.Search?.ToLowerInvariant() is { } search)
            rows = rows.Where(x => x.Code.ToLower().Contains(search) || x.Name.ToLower().Contains(search) ||
                x.Protocol.ToLower().Contains(search));
        return SortBy switch
        {
            null or "code" => Sort(rows, x => x.Code),
            "name" => Sort(rows, x => x.Name),
            "protocol" => Sort(rows, x => x.Protocol),
            "unit" => Sort(rows, x => x.Unit),
            "lifecycle" => Sort(rows, x => x.Lifecycle),
            _ => SortAudit(rows)
        };
    }

    public IOrderedQueryable<EquipmentProfileEntry> EquipmentProfiles(IQueryable<EquipmentProfileEntry> scoped)
    {
        var rows=Audit(scoped);
        if(Status is not null)
        {
            if(Status is not ("draft" or "approved" or "retired"))throw new ArgumentException("Invalid profile lifecycle.",nameof(Status));
            rows=rows.Where(x=>x.Lifecycle==Status);
        }
        if(Query.Search?.ToLowerInvariant() is { } search)
            rows=rows.Where(x=>x.Name.ToLower().Contains(search)||x.AssetCode.ToLower().Contains(search)||
                (x.Manufacturer!=null&&x.Manufacturer.ToLower().Contains(search))||(x.Model!=null&&x.Model.ToLower().Contains(search)));
        return SortBy switch
        {
            null or "name"=>Sort(rows,x=>x.Name),"assetCode"=>Sort(rows,x=>x.AssetCode),"revision"=>Sort(rows,x=>x.Revision),
            "manufacturer"=>Sort(rows,x=>x.Manufacturer),"model"=>Sort(rows,x=>x.Model),"lifecycle"=>Sort(rows,x=>x.Lifecycle),
            _=>SortAudit(rows)
        };
    }

    public IOrderedQueryable<EngineeringEntry> Engineering(IQueryable<EngineeringEntry> scoped)
    {
        var rows=Audit(scoped);
        if(Status is not null){
            if(Status is not ("draft" or "reviewed" or "retired"))throw new ArgumentException("Invalid engineering lifecycle.");
            rows=rows.Where(x=>x.Lifecycle==Status);
        }
        if(Query.Search?.ToLowerInvariant() is { } search)
            rows=rows.Where(x=>x.Code.ToLower().Contains(search)||x.Name.ToLower().Contains(search)||x.Reference.ToLower().Contains(search)||
                (x.ProjectCode!=null&&x.ProjectCode.ToLower().Contains(search)));
        return SortBy switch {
            null or "code"=>Sort(rows,x=>x.Code),"name"=>Sort(rows,x=>x.Name),"projectCode"=>Sort(rows,x=>x.ProjectCode),
            "category"=>Sort(rows,x=>x.Category),"quantity"=>Sort(rows,x=>x.Quantity),"outcome"=>Sort(rows,x=>x.Outcome),"evidenceSource"=>Sort(rows,x=>x.EvidenceSource),
            "lifecycle"=>Sort(rows,x=>x.Lifecycle),"occurredAt"=>Sort(rows,x=>x.OccurredAt),_=>SortAudit(rows)
        };
    }

    public IOrderedQueryable<AdvisoryRule> AdvisoryRules(IQueryable<AdvisoryRule> scoped)
    {
        var rows=Audit(scoped);
        if(Status is not null){
            if(Status is not ("active" or "retired"))throw new ArgumentException("Invalid advisory rule lifecycle.");
            rows=rows.Where(x=>x.Lifecycle==Status);
        }
        if(Query.Search?.ToLowerInvariant() is {} term)rows=rows.Where(x=>x.Name.ToLower().Contains(term)||x.ChannelCode.ToLower().Contains(term)||x.SourceKind.Contains(term));
        return SortBy switch {
            null or "name"=>Sort(rows,x=>x.Name),"channelCode"=>Sort(rows,x=>x.ChannelCode),"sourceKind"=>Sort(rows,x=>x.SourceKind),
            "direction"=>Sort(rows,x=>x.Direction),"threshold"=>Sort(rows,x=>x.Threshold),"severity"=>Sort(rows,x=>x.Severity),
            "lifecycle"=>Sort(rows,x=>x.Lifecycle),"lastObservedAt"=>Sort(rows,x=>x.LastObservedAt),_=>SortAudit(rows)
        };
    }

    public IOrderedQueryable<RetentionPolicy> Retention(IQueryable<RetentionPolicy> scoped)
    {
        var rows=Audit(scoped);
        if(Status is not null){
            if(Status is not ("enabled" or "disabled"))throw new ArgumentException("Invalid retention status.");
            var enabled=Status=="enabled";rows=rows.Where(x=>x.Enabled==enabled);
        }
        if(Query.Search?.ToLowerInvariant() is {} term)rows=rows.Where(x=>x.ChannelCode.ToLower().Contains(term));
        return SortBy switch {
            null or "channelCode"=>Sort(rows,x=>x.ChannelCode),"enabled"=>Sort(rows,x=>x.Enabled),
            "retentionDays"=>Sort(rows,x=>x.RetentionDays),"scheduleEnabled"=>Sort(rows,x=>x.ScheduleEnabled),"evidenceHold"=>Sort(rows,x=>x.EvidenceHold),"nextScheduledAt"=>Sort(rows,x=>x.NextScheduledAt),"lastScheduledAt"=>Sort(rows,x=>x.LastScheduledAt),"lastPurgeAt"=>Sort(rows,x=>x.LastPurgeAt),"totalPurged"=>Sort(rows,x=>x.TotalPurged),_=>SortAudit(rows)
        };
    }

    public IOrderedQueryable<FleetEntry> Fleet(IQueryable<FleetEntry> scoped)
    {
        var rows=Audit(scoped);
        if(Status is not null){
            if(Status is not ("recent-measured" or "stale-measured" or "fixture-only" or "no-data"))throw new ArgumentException("Invalid telemetry status.");
            rows=rows.Where(x=>x.DataStatus==Status);
        }
        if(Query.Search?.ToLowerInvariant() is {} term)rows=rows.Where(x=>x.Code.ToLower().Contains(term)||x.Name.ToLower().Contains(term)||x.SiteName.ToLower().Contains(term));
        return SortBy switch {
            null or "code"=>Sort(rows,x=>x.Code),"name"=>Sort(rows,x=>x.Name),"siteName"=>Sort(rows,x=>x.SiteName),"assetStatus"=>Sort(rows,x=>x.AssetStatus),
            "dataStatus"=>Sort(rows,x=>x.DataStatus),"approvedChannels"=>Sort(rows,x=>x.ApprovedChannels),"measuredChannels"=>Sort(rows,x=>x.MeasuredChannels),
            "onlineGateways"=>Sort(rows,x=>x.OnlineGateways),"lastGoodMeasuredAt"=>Sort(rows,x=>x.LastGoodMeasuredAt),"lastGoodFixtureAt"=>Sort(rows,x=>x.LastGoodFixtureAt),
            "unacknowledgedAdvisories"=>Sort(rows,x=>x.UnacknowledgedAdvisories),"retrofitProjects"=>Sort(rows,x=>x.RetrofitProjects),_=>SortAudit(rows)
        };
    }

    public IOrderedQueryable<ExternalReferenceEntry> ExternalReferences(IQueryable<ExternalReferenceEntry> scoped)
    {
        var rows=Audit(scoped);
        if(Status is not null){
            if(Status is not ("active" or "retired"))throw new ArgumentException("Invalid external reference lifecycle.");
            rows=rows.Where(x=>x.Lifecycle==Status);
        }
        if(Query.Search?.ToLowerInvariant() is {} term)rows=rows.Where(x=>x.AssetCode.ToLower().Contains(term)||x.SystemType.Contains(term)||x.SystemName.ToLower().Contains(term)||x.ExternalId.ToLower().Contains(term));
        return SortBy switch {
            null or "assetCode"=>Sort(rows,x=>x.AssetCode),"systemType"=>Sort(rows,x=>x.SystemType),"systemName"=>Sort(rows,x=>x.SystemName),
            "externalId"=>Sort(rows,x=>x.ExternalId),"lifecycle"=>Sort(rows,x=>x.Lifecycle),_=>SortAudit(rows)
        };
    }

    private IQueryable<T> Audit<T>(IQueryable<T> rows) where T : IDirectoryEntry
    {
        var audit = Query.Audit;
        if (audit.Created?.From is { } createdFrom) rows = rows.Where(x => x.CreatedAt >= createdFrom);
        if (audit.Created?.ToExclusive is { } createdTo) rows = rows.Where(x => x.CreatedAt < createdTo);
        if (audit.Updated?.From is { } updatedFrom) rows = rows.Where(x => x.UpdatedAt >= updatedFrom);
        if (audit.Updated?.ToExclusive is { } updatedTo) rows = rows.Where(x => x.UpdatedAt < updatedTo);
        if (audit.CreatedBy is { } creator) rows = rows.Where(x => x.CreatedBy == creator);
        if (audit.UpdatedBy is { } updater) rows = rows.Where(x => x.UpdatedBy == updater);
        return rows;
    }

    private IOrderedQueryable<T> SortAudit<T>(IQueryable<T> rows) where T : IDirectoryEntry => SortBy switch
    {
        "createdAt" => Sort(rows, x => x.CreatedAt),
        "updatedAt" => Sort(rows, x => x.UpdatedAt),
        "createdBy" => Sort(rows, x => x.CreatedBy),
        "updatedBy" => Sort(rows, x => x.UpdatedBy),
        _ => throw new ArgumentException("Invalid sort field.", nameof(SortBy))
    };

    private IOrderedQueryable<T> Sort<T, TKey>(IQueryable<T> rows, Expression<Func<T, TKey>> key)
        where T : IDirectoryEntry =>
        (Query.Descending ? rows.OrderByDescending(key) : rows.OrderBy(key)).ThenBy(x => x.Id);
}
