using System.Data;
using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Assets;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Assets;

public sealed class PostgresPilotWorkflow(NpgsqlDataSource source, TimeProvider clock) : IPilotWorkflow
{
    private readonly IdentityWrite writes = new(source, clock, Permissions.EngineeringManage);

    public async Task<PilotWorkflow> ReadAsync(SessionPrincipal actor, Guid projectId, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var (workflow, _) = await LoadAsync(connection, tx, actor, projectId, false, ct);
        await tx.CommitAsync(ct);
        return workflow;
    }

    public Task<SavedIdentity> ChangeAsync(SessionPrincipal actor, Guid projectId, PilotChange request, CancellationToken ct)
    {
        var change = PilotRules.Validate(request);
        var state = PilotRules.Next(change.Action);
        return writes.ExecuteAsync(actor, projectId, async (connection, tx, now, next) =>
        {
            // IdentityWrite holds the same workspace lock as engineering and evidence changes.
            var (workflow, snapshot) = await LoadAsync(connection, tx, actor, projectId,
                change.Action is "submit" or "approve", ct);
            if (change.Version != workflow.Version || change.ProjectVersion != workflow.ProjectVersion ||
                !workflow.AllowedActions.Contains(change.Action, StringComparer.Ordinal))
                throw new RecordVersionConflictException();

            await using var insert = new NpgsqlCommand("""
                INSERT INTO pilot_transitions(organization_id,workspace_id,project_id,project_version,profile_revision,
                    version,previous_version,action,state,reference,customer_reference,support_reference,
                    evidence_snapshot,actor_id,occurred_at)
                VALUES(@org,@work,@id,@project,@profile,@next,@previous,@action,@state,@reference,
                    @customer,@support,@snapshot,@actor,@now)
                """,connection,tx);
            IdentityWrite.Bind(insert, actor, projectId, now, next);
            insert.Parameters.AddWithValue("project", change.ProjectVersion);
            insert.Parameters.AddWithValue("profile", workflow.ProfileRevision);
            insert.Parameters.AddWithValue("previous", NpgsqlDbType.Uuid, (object?)change.Version ?? DBNull.Value);
            insert.Parameters.AddWithValue("action", change.Action);
            insert.Parameters.AddWithValue("state", state);
            insert.Parameters.AddWithValue("reference", change.Reference);
            insert.Parameters.AddWithValue("customer", change.CustomerReference ?? workflow.CustomerReference!);
            insert.Parameters.AddWithValue("support", change.SupportReference ?? workflow.SupportReference!);
            insert.Parameters.AddWithValue("snapshot", snapshot);
            await insert.ExecuteNonQueryAsync(ct);
            return "pilot." + change.Action;
        },ct);
    }

    private async Task<(PilotWorkflow Workflow,string Snapshot)> LoadAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, SessionPrincipal actor, Guid projectId, bool rehash, CancellationToken ct)
    {
        var report = await PostgresEngineeringRecords.ReadPilotReportAsync(connection,tx,actor.Scope,projectId,
            clock.GetUtcNow(),ct) ?? throw new KeyNotFoundException();
        var history = new List<PilotEvent>();
        string? customer = null, support = null, priorSnapshot = null;
        await using (var cmd = new NpgsqlCommand("""
            SELECT action,state,reference,actor_id,occurred_at,version,customer_reference,support_reference,evidence_snapshot
            FROM pilot_transitions WHERE organization_id=@org AND workspace_id=@work AND project_id=@id
            ORDER BY sequence DESC LIMIT 50
            """,connection,tx))
        {
            Scope(cmd,actor.Scope);
            cmd.Parameters.AddWithValue("id",projectId);
            await using var rows = await cmd.ExecuteReaderAsync(ct);
            while (await rows.ReadAsync(ct))
            {
                history.Add(new(rows.GetString(0),rows.GetString(1),rows.GetString(2),rows.GetGuid(3),
                    rows.GetFieldValue<DateTimeOffset>(4),rows.GetGuid(5)));
                customer ??= rows.GetString(6);
                support ??= rows.GetString(7);
                priorSnapshot ??= rows.GetString(8);
            }
        }

        // A new OEM approval or retirement changes the snapshot. An unpublished draft does not.
        // Keep the prior encoding for profiles with no OEM approval. Recompute byte
        // digests at both decision points, keeping normal page reads metadata-only.
        await using var query = new NpgsqlCommand("""
            SELECT p.version,coalesce(q.approved_revision=p.profile_revision AND q.lifecycle='approved',false),
                encode(sha256(convert_to(asset.version::text || ':' || site.version::text || ':' || p.version::text || ':' ||
                    coalesce(oem.version::text || ':','') || coalesce(string_agg(
                    e.id::text || ':' || e.version::text,',' ORDER BY e.id),''),'UTF8')),'hex'),
                NOT coalesce(bool_or(CASE
                    WHEN e.kind='validation' AND e.lifecycle<>'retired' AND e.category IN ('bench','hil','site')
                    THEN e.lifecycle<>'reviewed' OR e.evidence_source IS DISTINCT FROM 'measured'
                        OR c.id IS NULL OR a.digest IS DISTINCT FROM e.digest OR a.record_id IS NULL
                        OR CASE WHEN @rehash THEN encode(sha256(a.payload),'hex') IS DISTINCT FROM e.digest ELSE false END
                    ELSE false END),false), asset.status<>@inactive
            FROM engineering_records p
            JOIN equipment_profiles q ON (q.organization_id,q.workspace_id,q.id)=(p.organization_id,p.workspace_id,p.profile_id)
            JOIN assets asset ON (asset.organization_id,asset.workspace_id,asset.id)=(q.organization_id,q.workspace_id,q.asset_id)
            JOIN sites site ON (site.organization_id,site.workspace_id,site.id)=(asset.organization_id,asset.workspace_id,asset.site_id)
            LEFT JOIN LATERAL (
                SELECT o.version FROM oem_profile_revisions o
                 WHERE (o.organization_id,o.workspace_id,o.profile_id,o.profile_revision)
                    =(q.organization_id,q.workspace_id,q.id,p.profile_revision)
                   AND o.approved_by IS NOT NULL ORDER BY o.revision DESC LIMIT 1
            ) oem ON true
            LEFT JOIN engineering_records e ON (e.organization_id,e.workspace_id,e.project_id,e.profile_id,e.profile_revision)
                =(p.organization_id,p.workspace_id,p.id,p.profile_id,p.profile_revision)
            LEFT JOIN engineering_records c ON (c.organization_id,c.workspace_id,c.project_id,c.profile_id,c.profile_revision,c.id,c.version,c.category)
                =(e.organization_id,e.workspace_id,e.project_id,e.profile_id,e.profile_revision,e.test_case_id,e.test_case_version,e.category)
                AND c.kind='test-case' AND c.lifecycle='reviewed'
            LEFT JOIN stored_evidence_artifacts a ON (a.organization_id,a.workspace_id,a.record_id)
                =(e.organization_id,e.workspace_id,e.id) AND e.kind='validation' AND e.category IN ('bench','hil','site')
            WHERE p.organization_id=@org AND p.workspace_id=@work AND p.id=@id AND p.kind='project'
            GROUP BY p.id,q.id,asset.id,site.id,oem.version
            """,connection,tx);
        Scope(query,actor.Scope);
        query.Parameters.AddWithValue("id", projectId);
        query.Parameters.AddWithValue("rehash", rehash);
        query.Parameters.AddWithValue("inactive",(int)Robotics.Domain.Assets.AssetStatus.Inactive);
        await using var row = await query.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) throw new KeyNotFoundException();
        var projectVersion = row.GetGuid(0);
        var currentProfile = row.GetBoolean(1);
        var snapshot = row.GetString(2);
        var last = history.FirstOrDefault();
        var state = last?.State ?? "unregistered";
        var changed = (state is "submitted" or "documented") && snapshot != priorSnapshot;
        var blockers = PilotRules.Blockers(report,currentProfile,row.GetBoolean(3),changed,row.GetBoolean(4));
        var active = currentProfile && report.ProjectLifecycle!="retired" && actor.HasPermission(Permissions.EngineeringManage);
        var actions = PilotRules.Allowed(state,active,report.ProjectLifecycle=="reviewed",last?.ActorId!=actor.ActorId,blockers);
        return (new PilotWorkflow(projectId,projectVersion,report.ProfileRevision,last?.Version,state,customer,
            support,actions,blockers,history.ToArray()),snapshot);
    }
}
