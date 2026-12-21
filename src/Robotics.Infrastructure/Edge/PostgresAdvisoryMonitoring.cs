using System.Data;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Edge;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Email;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Edge;
public sealed class PostgresAdvisoryMonitoring(NpgsqlDataSource source,RegistryDbContext db,TimeProvider clock,EmailOutboxWriter mail):IAdvisoryMonitoring
{
    private readonly IdentityWrite writes=new(source,clock,Permissions.AdvisoryManage);
    internal static async Task EvaluateAsync(NpgsqlConnection c,NpgsqlTransaction tx,DeviceIdentity device,ObservationInput sample,Guid observationId,DateTimeOffset observed,DateTimeOffset received,CancellationToken ct)
    {
        // Channel lock held by ingest. Evaluate only newer, fresh, good samples on the exact approved revision.
        await using var command=new NpgsqlCommand("""
          WITH candidates AS (
            SELECT id,triggered AS was_triggered,(CASE direction WHEN 'above' THEN @value>threshold ELSE @value<threshold END) AS next_state
            FROM advisory_rules WHERE organization_id=@org AND workspace_id=@work AND channel_id=@channel AND approved_revision=@revision
            AND lifecycle='active' AND (last_observed_at IS NULL OR last_observed_at<@observed) FOR UPDATE
          ), changed AS (
            UPDATE advisory_rules r SET triggered=x.next_state,last_observed_at=@observed
            FROM candidates x WHERE r.id=x.id RETURNING r.id,x.was_triggered,x.next_state
          )
          INSERT INTO advisory_events(id,organization_id,workspace_id,rule_id,observation_id,observed_at,value,created_at,updated_at,version)
          SELECT gen_random_uuid(),@org,@work,id,@observation,@observed,@value,@received,@received,gen_random_uuid()
          FROM changed WHERE next_state AND NOT was_triggered
          """,c,tx);
        DeviceAccess.Bind(command,device);
        command.Parameters.AddWithValue("channel",sample.ChannelId);command.Parameters.AddWithValue("revision",sample.ApprovedRevision);
        command.Parameters.AddWithValue("observation",observationId);command.Parameters.AddWithValue("observed",observed);
        command.Parameters.AddWithValue("received",received);command.Parameters.AddWithValue("value",sample.Value);
        await command.ExecuteNonQueryAsync(ct);
    }
    private IQueryable<AdvisoryRule> RuleRows(RecordScope scope)=>db.Database.SqlQueryRaw<AdvisoryRule>("""
        SELECT r.id AS "Id",r.channel_id AS "ChannelId",c.code AS "ChannelCode",c.source_kind AS "SourceKind",c.unit AS "Unit",
        r.approved_revision AS "ApprovedRevision",r.name AS "Name",r.direction AS "Direction",r.threshold AS "Threshold",r.severity AS "Severity",
        r.lifecycle AS "Lifecycle",r.triggered AS "Triggered",r.last_observed_at AS "LastObservedAt",
        r.created_by AS "CreatedBy",r.created_at AS "CreatedAt",r.updated_by AS "UpdatedBy",r.updated_at AS "UpdatedAt",r.version AS "Version"
        FROM advisory_rules r JOIN observation_channels c ON (r.organization_id,r.workspace_id,r.channel_id)=(c.organization_id,c.workspace_id,c.id)
        WHERE r.organization_id=@org AND r.workspace_id=@work
        """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));
    private IQueryable<AdvisoryEvent> EventRows(RecordScope scope)=>db.Database.SqlQueryRaw<AdvisoryEvent>("""
        SELECT e.id AS "Id",e.rule_id AS "RuleId",e.observation_id AS "ObservationId",r.name AS "Name",c.code AS "ChannelCode",c.source_kind AS "SourceKind",
        c.unit AS "Unit",r.severity AS "Severity",r.direction AS "Direction",r.threshold AS "Threshold",e.value AS "Value",e.observed_at AS "ObservedAt",
        CASE WHEN e.acknowledged_by IS NULL THEN 'unacknowledged' ELSE 'acknowledged' END AS "Status",
        NULL::uuid AS "CreatedBy",e.created_at AS "CreatedAt",e.acknowledged_by AS "UpdatedBy",e.updated_at AS "UpdatedAt",e.version AS "Version",
        e.acknowledgment AS "Acknowledgment",e.acknowledged_at AS "AcknowledgedAt"
        FROM advisory_events e JOIN advisory_rules r ON (e.organization_id,e.workspace_id,e.rule_id)=(r.organization_id,r.workspace_id,r.id)
        JOIN observation_channels c ON (r.organization_id,r.workspace_id,r.channel_id)=(c.organization_id,c.workspace_id,c.id)
        WHERE e.organization_id=@org AND e.workspace_id=@work
        """,new NpgsqlParameter("org",scope.OrganizationId),new NpgsqlParameter("work",scope.WorkspaceId));
    public async Task<PageResult<AdvisoryRule>> RulesAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct)
    {
        var all=RuleRows(scope);return await Page(all,f.AdvisoryRules(all),f.Query,ct);
    }
    public async Task<PageResult<AdvisoryEvent>> EventsAsync(RecordScope scope,DirectoryFilters f,CancellationToken ct)
    {
        var all=EventRows(scope);var rows=all;var a=f.Query.Audit;
        if(a.Created?.From is {} cf)rows=rows.Where(x=>x.CreatedAt>=cf);
        if(a.Created?.ToExclusive is {} ce)rows=rows.Where(x=>x.CreatedAt<ce);
        if(a.Updated?.From is {} uf)rows=rows.Where(x=>x.UpdatedAt>=uf);
        if(a.Updated?.ToExclusive is {} ue)rows=rows.Where(x=>x.UpdatedAt<ue);
        if(a.CreatedBy is {} cb)rows=rows.Where(x=>x.CreatedBy==cb);
        if(a.UpdatedBy is {} ub)rows=rows.Where(x=>x.UpdatedBy==ub);
        if(f.Status is {} status){
            if(status is not ("unacknowledged" or "acknowledged"))throw new ArgumentException("Invalid advisory status.");
            rows=rows.Where(x=>x.Status==status);
        }
        if(f.Query.Search?.ToLowerInvariant() is {} term)rows=rows.Where(x=>x.Name.ToLower().Contains(term)||x.ChannelCode.ToLower().Contains(term)||x.SourceKind.Contains(term));
        IOrderedQueryable<AdvisoryEvent> Sort<T>(Expression<Func<AdvisoryEvent,T>> expr)=>(f.Query.Descending?rows.OrderByDescending(expr):rows.OrderBy(expr)).ThenBy(x=>x.Id);
        var ordered=f.SortBy switch {
            null or "createdAt"=>Sort(x=>x.CreatedAt),"updatedAt"=>Sort(x=>x.UpdatedAt),"createdBy"=>Sort(x=>x.CreatedBy),"updatedBy"=>Sort(x=>x.UpdatedBy),
            "name"=>Sort(x=>x.Name),"channelCode"=>Sort(x=>x.ChannelCode),"sourceKind"=>Sort(x=>x.SourceKind),"severity"=>Sort(x=>x.Severity),
            "value"=>Sort(x=>x.Value),"observedAt"=>Sort(x=>x.ObservedAt),"status"=>Sort(x=>x.Status),_=>throw new ArgumentException("Invalid sort field.")};
        return await Page(all,ordered,f.Query,ct);
    }
    private async Task<PageResult<T>> Page<T>(IQueryable<T> all,IOrderedQueryable<T> rows,ListQuery q,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var total=await all.LongCountAsync(ct);var count=await rows.LongCountAsync(ct);var page=await rows.Skip(q.Offset).Take(q.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);return new(page,q.Page,q.PageSize,count,total);
    }
    public Task<SavedIdentity> CreateAsync(SessionPrincipal actor,CreateAdvisoryRule r,CancellationToken ct)
    {
        r=AdvisoryRules.Validate(r);var id=Guid.NewGuid();
        return writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            // Serialize with ingest and channel retirement. Bound rule expansion per channel.
            await using var channel=new NpgsqlCommand("SELECT 1 FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND id=@channel AND lifecycle='approved' FOR UPDATE",c,tx);
            Scope(channel,actor.Scope);channel.Parameters.AddWithValue("channel",r.ChannelId);
            if(await channel.ExecuteScalarAsync(ct) is null)throw new KeyNotFoundException();
            await using var cmd=new NpgsqlCommand("""
              INSERT INTO advisory_rules(id,organization_id,workspace_id,channel_id,approved_revision,name,direction,threshold,severity,lifecycle,created_by,created_at,updated_by,updated_at,version)
              SELECT @id,@org,@work,id,approved_revision,@name,@direction,@threshold,@severity,'active',@actor,@now,@actor,@now,@next
              FROM observation_channels WHERE organization_id=@org AND workspace_id=@work AND id=@channel AND lifecycle='approved'
              AND (SELECT count(*) FROM advisory_rules WHERE channel_id=@channel AND lifecycle='active')<20
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("channel",r.ChannelId);cmd.Parameters.AddWithValue("name",r.Name);
            cmd.Parameters.AddWithValue("direction",r.Direction);cmd.Parameters.AddWithValue("threshold",r.Threshold);cmd.Parameters.AddWithValue("severity",r.Severity);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new IdentityConflictException();return "advisory-rule.created";
        },ct);
    }
    public Task<SavedIdentity> RetireAsync(SessionPrincipal actor,Guid id,RetireAdvisory r,CancellationToken ct)=>
        writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            if(r.Version==Guid.Empty)throw new ArgumentException("Version required.");
            await using var cmd=new NpgsqlCommand("""
              UPDATE advisory_rules SET lifecycle='retired',version=@next,updated_by=@actor,updated_at=@now
              WHERE organization_id=@org AND workspace_id=@work AND id=@id AND lifecycle='active' AND version=@expected
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("expected",r.Version);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();return "advisory-rule.retired";
        },ct);
    public Task<SavedIdentity> AcknowledgeAsync(SessionPrincipal actor,Guid id,AcknowledgeAdvisory r,CancellationToken ct)=>
        writes.ExecuteAsync(actor,id,async(c,tx,now,next)=>{
            var note=IdentityRules.Name(r.Note,500);if(r.Version==Guid.Empty)throw new ArgumentException("Version required.");
            await using var cmd=new NpgsqlCommand("""
              UPDATE advisory_events SET acknowledged_by=@actor,acknowledgment=@note,acknowledged_at=@now,updated_at=@now,version=@next
              WHERE organization_id=@org AND workspace_id=@work AND id=@id AND acknowledged_by IS NULL AND version=@expected
              """,c,tx);
            IdentityWrite.Bind(cmd,actor,id,now,next);cmd.Parameters.AddWithValue("expected",r.Version);cmd.Parameters.AddWithValue("note",note);
            if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new RecordVersionConflictException();
            return "advisory-event.acknowledged";
        },ct);
    public async Task<EmailReceipt> NotifySelfAsync(SessionPrincipal actor,Guid id,CancellationToken ct)
    {
        if(!mail.Settings.Enabled)throw new EmailUnavailableException();
        await using var c=await source.OpenConnectionAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);var now=clock.GetUtcNow();
        await LockPermissionAsync(c,tx,actor,Permissions.AdvisoryManage,now,ct);
        await using var cmd=new NpgsqlCommand("""
          SELECT verified_email FROM identity_accounts WHERE organization_id=@org AND workspace_id=@work AND id=@actor AND enabled AND deleted_at IS NULL
          AND EXISTS(SELECT 1 FROM advisory_events WHERE organization_id=@org AND workspace_id=@work AND id=@event)
          """,c,tx);
        Scope(cmd,actor.Scope);cmd.Parameters.AddWithValue("actor",actor.ActorId);cmd.Parameters.AddWithValue("event",id);
        if(await cmd.ExecuteScalarAsync(ct) is not string recipient)throw new ArgumentException("An accessible event and verified email are required.");
        await using var limit=new NpgsqlCommand("""
          SELECT 1 FROM email_outbox WHERE organization_id=@org AND workspace_id=@work AND target_id=@actor AND template='advisory' AND created_at>@since LIMIT 1
          """,c,tx);
        Scope(limit,actor.Scope);limit.Parameters.AddWithValue("actor",actor.ActorId);limit.Parameters.AddWithValue("since",now.AddMinutes(-1));
        if(await limit.ExecuteScalarAsync(ct) is not null)throw new IdentityConflictException();
        // Only a neutral notification and event identifier; no process measurements or OT details in email.
        var receipt=await mail.EnqueueAsync(c,tx,actor,actor.ActorId,recipient,"advisory",new("AxonForge advisory event",$"Review advisory event {id} in your authenticated AxonForge workspace. This is not a safety alarm or instruction to operate equipment."),now,now.AddHours(1),null,ct);
        await tx.CommitAsync(ct);return receipt;
    }
}
