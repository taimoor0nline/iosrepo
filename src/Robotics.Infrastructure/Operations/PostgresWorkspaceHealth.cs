using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Operations;

namespace Robotics.Infrastructure.Operations;

public sealed class PostgresWorkspaceHealth(NpgsqlDataSource source, TimeProvider clock) : IWorkspaceHealth
{
    public async Task<WorkspaceHealthSummary> ReadAsync(SessionPrincipal actor, CancellationToken ct)
    {
        OperationsAccess.RequireHumanAdministrator(actor);
        var now=clock.GetUtcNow();
        // Match the existing fleet freshness boundary. A heartbeat indicates communication only.
        await using var cmd=source.CreateCommand("""
            SELECT count(*), count(*) FILTER(WHERE state='pending'),
                   count(*) FILTER(WHERE state='active'), count(*) FILTER(WHERE state='revoked'),
                   count(*) FILTER(WHERE state='active' AND last_seen_at BETWEEN @fresh AND @now),
                   count(*) FILTER(WHERE state='active' AND last_seen_at BETWEEN @fresh AND @now AND device_status='degraded'),
                   max(last_seen_at) FILTER(WHERE state='active' AND last_seen_at<=@now)
            FROM edge_credentials WHERE organization_id=@org AND workspace_id=@work
            """);
        cmd.CommandTimeout=5;
        cmd.Parameters.AddWithValue("org",actor.Scope.OrganizationId);
        cmd.Parameters.AddWithValue("work",actor.Scope.WorkspaceId);
        cmd.Parameters.AddWithValue("now",now);cmd.Parameters.AddWithValue("fresh",now.AddSeconds(-90));
        await using var reader=await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(actor.Scope.WorkspaceId,now,reader.GetInt64(0),reader.GetInt64(1),reader.GetInt64(2),reader.GetInt64(3),
            reader.GetInt64(4),reader.GetInt64(2)-reader.GetInt64(4),reader.GetInt64(5),
            reader.IsDBNull(6)?null:reader.GetFieldValue<DateTimeOffset>(6));
    }
}
