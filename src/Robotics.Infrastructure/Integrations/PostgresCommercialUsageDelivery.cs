using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Integrations;

// The local immutable capture ID is the provider's idempotency key. Only measured
// captures generated after the explicit deployment cutoff are eligible.
public sealed class PostgresCommercialUsageDelivery(NpgsqlDataSource source,CommercialSettings settings,CorePlatformProductClient remote,TimeProvider clock):ICommercialUsageDelivery
{
    private NpgsqlCommand Bind(string sql,RecordScope scope,CommercialMapping mapping)
    {
        var cmd=source.CreateCommand(sql);
        Scope(cmd,scope);cmd.Parameters.AddWithValue("tenant",mapping.TenantId);
        cmd.Parameters.AddWithValue("metric",settings.UsageMetricCode!);
        cmd.Parameters.AddWithValue("start",settings.UsageStartUtc!.Value);
        cmd.Parameters.AddWithValue("now",clock.GetUtcNow());
        cmd.CommandTimeout=5;
        return cmd;
    }
    public async Task<UsageReconciliation> ReconcileAsync(RecordScope scope, DateOnly from, DateOnly to, CancellationToken ct)
    {
        UsageReconciliationRules.Validate(from,to,clock.GetUtcNow());
        UsageReconciliation Unknown(string state) => new(state,settings.UsageMetricCode,from,to);
        if (!settings.Enabled || !settings.UsageDeliveryEnabled) return Unknown("disabled");
        if (settings.For(scope) is not {} mapping) return Unknown("unmapped");
        if (mapping.UsageReadTokenFile is null) return Unknown("unconfigured");

        var local = new List<LocalCaptureReceipt>();
        // Close the reader and release its connection before going to the provider.
        await using (var cmd = Bind("""
            SELECT u.id, (u.generated_at AT TIME ZONE 'UTC')::date, d.accepted_at IS NOT NULL,
                   u.generated_at < @now - interval '7 days' + interval '1 minute',
                   d.event_id IS NOT NULL AND (d.tenant_id<>@tenant OR d.metric_code<>@metric)
            FROM simulation_capture_usage u LEFT JOIN capture_usage_delivery d ON d.event_id=u.id
            WHERE u.organization_id=@org AND u.workspace_id=@work AND u.source_kind='measured'
              AND u.generated_at>=@start AND u.generated_at>=@from AND u.generated_at<@end
            LIMIT @limit
            """,scope,mapping))
        {
            cmd.Parameters.AddWithValue("from",from.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc));
            cmd.Parameters.AddWithValue("end",to.AddDays(1).ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc));
            cmd.Parameters.AddWithValue("limit",UsageReconciliationRules.MaxRows+1);
            await using var rows = await cmd.ExecuteReaderAsync(ct);
            while (await rows.ReadAsync(ct))
                local.Add(new(rows.GetGuid(0),rows.GetFieldValue<DateOnly>(1),rows.GetBoolean(2),rows.GetBoolean(3),rows.GetBoolean(4)));
        }
        if (local.Count > UsageReconciliationRules.MaxRows) return Unknown("limit-exceeded");
        var response = await remote.ReadUsageAsync(mapping,from,to,ct);
        return response.Rows is null ? Unknown(response.State)
            : UsageReconciliationRules.Compare(settings.UsageMetricCode!,from,to,local,response.Rows);
    }

    public async Task<UsageDeliveryStatus> ReadAsync(RecordScope scope,CancellationToken ct)
    {
        if(!settings.Enabled||!settings.UsageDeliveryEnabled)return new("disabled",null,0,0,0,0);
        if(settings.For(scope) is not {} mapping)return new("unmapped",settings.UsageMetricCode,0,0,0,0);
        await using var cmd=Bind("""
           SELECT count(*) FILTER(WHERE d.accepted_at IS NULL AND u.generated_at>=@now-interval '7 days'+interval '1 minute'
                 AND (d.event_id IS NULL OR (d.tenant_id=@tenant AND d.metric_code=@metric))),
             count(*) FILTER(WHERE d.accepted_at IS NOT NULL AND d.tenant_id=@tenant AND d.metric_code=@metric),
             count(*) FILTER(WHERE d.accepted_at IS NULL AND u.generated_at<@now-interval '7 days'+interval '1 minute'
                 AND (d.event_id IS NULL OR (d.tenant_id=@tenant AND d.metric_code=@metric))),
             count(*) FILTER(WHERE d.event_id IS NOT NULL AND (d.tenant_id<>@tenant OR d.metric_code<>@metric))
           FROM simulation_capture_usage u LEFT JOIN capture_usage_delivery d ON d.event_id=u.id
           WHERE u.organization_id=@org AND u.workspace_id=@work AND u.source_kind='measured' AND u.generated_at>=@start
           """,scope,mapping);
        await using var row=await cmd.ExecuteReaderAsync(ct);await row.ReadAsync(ct);
        return new("enabled",settings.UsageMetricCode,row.GetInt64(0),row.GetInt64(1),row.GetInt64(2),row.GetInt64(3));
    }
    public async Task<UsageDeliveryStatus> SubmitAsync(SessionPrincipal actor,CancellationToken ct)
    {
        var scope=actor.Scope;
        await DeliverAsync(scope,actor.ActorId,ct);
        return await ReadAsync(scope,ct);
    }
    public Task SubmitScheduledAsync(RecordScope scope,CancellationToken ct)
    {
        // Deployment opt-in and exact configured scope; no fabricated human actor.
        return settings.ScheduledUsageDeliveryEnabled?DeliverAsync(scope,null,ct):Task.CompletedTask;
    }
    private async Task DeliverAsync(RecordScope scope,Guid? actorId,CancellationToken ct)
    {
        if(!settings.Enabled||!settings.UsageDeliveryEnabled||settings.For(scope) is not {} mapping)return;
        // Freeze destination/metric before first network attempt. Retries cannot
        // be redirected after a mapping edit. Provider accepts exact duplicates.
        await using(var reserve=Bind("""
            INSERT INTO capture_usage_delivery(event_id,tenant_id,metric_code)
            SELECT u.id,@tenant,@metric FROM simulation_capture_usage u
            WHERE u.organization_id=@org AND u.workspace_id=@work AND u.source_kind='measured'
              AND u.generated_at>=@start AND u.generated_at>=@now-interval '7 days'+interval '1 minute'
              AND NOT EXISTS(SELECT 1 FROM capture_usage_delivery d WHERE d.event_id=u.id)
            ORDER BY u.generated_at,u.id LIMIT 5 ON CONFLICT DO NOTHING
            """,scope,mapping))await reserve.ExecuteNonQueryAsync(ct);
        var work=new List<(Guid Id,DateTimeOffset Generated)>();
        await using(var select=Bind("""
            WITH candidates AS (
              SELECT d.event_id FROM capture_usage_delivery d JOIN simulation_capture_usage u ON u.id=d.event_id
              WHERE u.organization_id=@org AND u.workspace_id=@work AND u.source_kind='measured'
                AND u.generated_at>=@start AND u.generated_at>=@now-interval '7 days'+interval '1 minute'
                AND d.tenant_id=@tenant AND d.metric_code=@metric AND d.accepted_at IS NULL
                AND (d.last_attempt_at IS NULL OR d.last_attempt_at<=@now-interval '30 seconds')
              -- A failed receipt rejoins the queue at its last attempt. Five
              -- persistent failures must not occupy every scheduled batch.
              ORDER BY coalesce(d.last_attempt_at,u.generated_at),u.generated_at,u.id
              LIMIT 5 FOR UPDATE OF d SKIP LOCKED
            ), claimed AS (
              UPDATE capture_usage_delivery d SET attempts=attempts+1,last_attempt_at=@now
              FROM candidates c WHERE d.event_id=c.event_id RETURNING d.event_id
            ), audit AS (
              INSERT INTO identity_events(id,organization_id,workspace_id,actor_id,target_id,action,occurred_at,correlation_id)
              SELECT gen_random_uuid(),@org,@work,@actor,event_id,@action,@now,gen_random_uuid() FROM claimed
            )
            SELECT u.id,u.generated_at FROM claimed c JOIN simulation_capture_usage u ON u.id=c.event_id
            """,scope,mapping))
        {
            select.Parameters.AddWithValue("actor",NpgsqlDbType.Uuid,(object?)actorId??DBNull.Value);
            select.Parameters.AddWithValue("action",actorId.HasValue?"commercial.usage-attempted":"commercial.usage-auto-attempted");
            await using var rows=await select.ExecuteReaderAsync(ct);
            while(await rows.ReadAsync(ct))work.Add((rows.GetGuid(0),rows.GetFieldValue<DateTimeOffset>(1)));
        }
        foreach(var (id,generated) in work)
        {
            if(!await remote.SubmitAsync(mapping,id,settings.UsageMetricCode!,generated,ct))continue;
            await using var accepted=source.CreateCommand("""
               WITH accepted AS (
                 UPDATE capture_usage_delivery SET accepted_at=@now WHERE event_id=@id AND tenant_id=@tenant AND metric_code=@metric AND accepted_at IS NULL RETURNING event_id
               )
               INSERT INTO identity_events(id,organization_id,workspace_id,actor_id,target_id,action,occurred_at,correlation_id)
               SELECT gen_random_uuid(),@org,@work,@actor,event_id,@action,@now,gen_random_uuid() FROM accepted
               """);
            Scope(accepted,scope);accepted.CommandTimeout=5;
            accepted.Parameters.AddWithValue("actor",NpgsqlDbType.Uuid,(object?)actorId??DBNull.Value);
            accepted.Parameters.AddWithValue("action",actorId.HasValue?"commercial.usage-accepted":"commercial.usage-auto-accepted");
            accepted.Parameters.AddWithValue("now",clock.GetUtcNow());accepted.Parameters.AddWithValue("id",id);
            accepted.Parameters.AddWithValue("tenant",mapping.TenantId);accepted.Parameters.AddWithValue("metric",settings.UsageMetricCode!);
            await accepted.ExecuteNonQueryAsync(ct);
        }
    }
}
