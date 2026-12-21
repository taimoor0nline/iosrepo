using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Persistence;
namespace Robotics.Infrastructure.Edge;
public sealed class PostgresFleetOverview(RegistryDbContext db,TimeProvider clock):IFleetOverview
{
    public async Task<PageResult<FleetEntry>> ListAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct)
    {
        var now=clock.GetUtcNow();
        var rows=db.Database.SqlQueryRaw<FleetEntry>("""
          SELECT a.id AS "Id",a.code AS "Code",a.name AS "Name",s.name AS "SiteName",
            CASE a.status WHEN 0 THEN 'planned' WHEN 1 THEN 'active' ELSE 'inactive' END AS "AssetStatus",
            telemetry.approved AS "ApprovedChannels",telemetry.measured AS "MeasuredChannels",telemetry.gateways AS "LinkedGateways",telemetry.online AS "OnlineGateways",
            history.measured_at AS "LastGoodMeasuredAt",history.fixture_at AS "LastGoodFixtureAt",
            CASE WHEN history.measured_at>=@fresh THEN 'recent-measured'
                 WHEN history.measured_at IS NOT NULL THEN 'stale-measured'
                 WHEN history.fixture_at IS NOT NULL THEN 'fixture-only' ELSE 'no-data' END AS "DataStatus",
            alerts.unacknowledged AS "UnacknowledgedAdvisories",projects.total AS "RetrofitProjects",
            a.created_by AS "CreatedBy",a.created_at AS "CreatedAt",a.updated_by AS "UpdatedBy",a.updated_at AS "UpdatedAt",a.version AS "Version"
          FROM assets a JOIN sites s ON (s.organization_id,s.workspace_id,s.id)=(a.organization_id,a.workspace_id,a.site_id)
          CROSS JOIN LATERAL (
            SELECT count(*) AS approved,count(*) FILTER (WHERE c.source_kind='measured') AS measured,
                count(DISTINCT c.gateway_id) AS gateways,
                count(DISTINCT c.gateway_id) FILTER (WHERE g.state='active' AND g.last_seen_at>=@gateway_fresh AND g.last_seen_at<=@now) AS online
            FROM observation_channels c LEFT JOIN edge_credentials g ON (g.organization_id,g.workspace_id,g.edge_id)=(c.organization_id,c.workspace_id,c.gateway_id)
            WHERE (c.organization_id,c.workspace_id,c.asset_id)=(a.organization_id,a.workspace_id,a.id) AND c.lifecycle='approved'
          ) telemetry
          CROSS JOIN LATERAL (
            SELECT max(o.observed_at) FILTER (WHERE c.source_kind='measured') AS measured_at,
                max(o.observed_at) FILTER (WHERE c.source_kind='fixture') AS fixture_at
            FROM observation_channels c CROSS JOIN LATERAL(
              SELECT observed_at FROM observations o WHERE o.channel_id=c.id AND o.quality='good' AND o.observed_at<=@now ORDER BY observed_at DESC LIMIT 1
            ) o
            WHERE (c.organization_id,c.workspace_id,c.asset_id)=(a.organization_id,a.workspace_id,a.id) AND c.lifecycle='approved'
          ) history
          CROSS JOIN LATERAL (
            SELECT count(*) AS unacknowledged FROM advisory_events e
            JOIN advisory_rules r ON (e.organization_id,e.workspace_id,e.rule_id)=(r.organization_id,r.workspace_id,r.id)
            JOIN observation_channels c ON (c.organization_id,c.workspace_id,c.id)=(r.organization_id,r.workspace_id,r.channel_id)
            WHERE (c.organization_id,c.workspace_id,c.asset_id)=(a.organization_id,a.workspace_id,a.id) AND e.acknowledged_by IS NULL
          ) alerts
          CROSS JOIN LATERAL (
            SELECT count(*) AS total FROM engineering_records e JOIN equipment_profiles p ON (e.organization_id,e.workspace_id,e.profile_id)=(p.organization_id,p.workspace_id,p.id)
            WHERE (p.organization_id,p.workspace_id,p.asset_id)=(a.organization_id,a.workspace_id,a.id) AND e.kind='project' AND e.lifecycle<>'retired'
          ) projects
          WHERE a.organization_id=@org AND a.workspace_id=@work
          """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId),
            new NpgsqlParameter("now",now),new NpgsqlParameter("fresh",now.AddMinutes(-5)),new NpgsqlParameter("gateway_fresh",now.AddSeconds(-90)));
        var filtered = f.Fleet(rows);
        var assets = AssetLists.Prepare(db.Assets, scope, f.Query,
            f.SortBy == "name" ? AssetSortField.Name : AssetSortField.Code);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // The scoped site FK and each single-row aggregate preserve one row per asset.
        var total = await assets.Scoped.LongCountAsync(ct);
        long count;
        IQueryable<FleetEntry> page;
        if (f.Status is null && f.Query.Search is null && f.SortBy is null or "code" or "name")
        {
            // These sorts and audit filters depend only on assets. Limit the expensive
            // telemetry projection to the selected IDs, retaining the final stable order.
            count = ReferenceEquals(assets.Scoped, assets.Filtered)
                ? total : await assets.Filtered.LongCountAsync(ct);
            var ids = assets.Items.Select(a => a.Id);
            page = filtered.Where(row => ids.Contains(row.Id));
        }
        else
        {
            // Search includes the site name, and status and derived sorts need fleet data.
            count = await filtered.LongCountAsync(ct);
            page = filtered.Skip(f.Query.Offset).Take(f.Query.PageSize);
        }
        var list = await page.ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(list, f.Query.Page, f.Query.PageSize, count, total);
    }
}
