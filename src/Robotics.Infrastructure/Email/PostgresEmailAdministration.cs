using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Infrastructure.Persistence;
using System.Data;
using System.Net.Mail;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;
using Robotics.Infrastructure.Identity;

namespace Robotics.Infrastructure.Email;

public sealed class PostgresEmailAdministration(NpgsqlDataSource source, RegistryDbContext db,
    EmailOutboxWriter writer, TimeProvider clock) : IEmailAdministration
{
    public EmailSettings Settings => writer.Settings;

    private static void RequireAdmin(SessionPrincipal actor)
    {
        if (actor.IsService || !actor.HasPermission(Permissions.IdentityManage)) throw new UnauthorizedAccessException();
    }

    public async Task<VerifiedRecipient> GetRecipientAsync(SessionPrincipal actor, Guid userId, CancellationToken ct)
    {
        RequireAdmin(actor);
        await using var command = source.CreateCommand("""
            SELECT a.verified_email,a.version FROM identity_accounts a JOIN actors p USING(organization_id,workspace_id,id)
            WHERE a.organization_id=@org AND a.workspace_id=@work AND a.id=@id AND p.kind=0 AND a.deleted_at IS NULL
            """);
        Scope(command, actor.Scope);
        command.Parameters.AddWithValue("id", userId);
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) throw new KeyNotFoundException();
        return new VerifiedRecipient(row.IsDBNull(0) ? null : row.GetString(0), row.GetGuid(1));
    }

    public async Task SetRecipientAsync(SessionPrincipal actor, Guid userId, SetRecipient request, CancellationToken ct)
    {
        RequireAdmin(actor);
        // Verification is an explicit administrator attestation after an independent private identity check.
        if (request.Address is { } address && (!request.Verified || address.Length > 254 ||
            !MailAddress.TryCreate(address, out var parsed) || parsed.Address != address))
            throw new ArgumentException("A verified single email address is required.", "address");
        if (request.Version == Guid.Empty) throw new ArgumentException("A version is required.", "version");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await LockAdministratorAsync(connection, tx, actor, clock.GetUtcNow(), ct);
        var now = clock.GetUtcNow();
        await using var command = new NpgsqlCommand("""
            UPDATE identity_accounts a SET verified_email=@email,version=@next,updated_by=@actor,updated_at=@now,
              recovery_hash=NULL,recovery_expires_at=NULL
            FROM actors p WHERE (p.organization_id,p.workspace_id,p.id)=(a.organization_id,a.workspace_id,a.id)
              AND a.organization_id=@org AND a.workspace_id=@work AND a.id=@id AND p.kind=0
              AND a.deleted_at IS NULL AND a.version=@version
            """, connection, tx);
        IdentityWrite.Bind(command, actor, userId, now, Guid.NewGuid());
        command.Parameters.AddWithValue("version", request.Version);
        command.Parameters.AddWithValue("email", NpgsqlDbType.Text, (object?)request.Address ?? DBNull.Value);
        if (await command.ExecuteNonQueryAsync(ct) != 1) throw new Robotics.Domain.Records.RecordVersionConflictException();
        await RecordEvent(connection, tx, actor.Scope, actor.ActorId, userId, "email.recipient-updated", now, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<EmailReceipt> QueueTestAsync(SessionPrincipal actor, CancellationToken ct)
    {
        RequireAdmin(actor);
        if (!Settings.Enabled) throw new EmailUnavailableException();
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        await LockAdministratorAsync(connection, tx, actor, now, ct);
        await using var command = new NpgsqlCommand("""
            SELECT verified_email FROM identity_accounts WHERE organization_id=@org AND workspace_id=@work AND id=@actor
            """, connection, tx);
        Scope(command, actor.Scope);
        command.Parameters.AddWithValue("actor", actor.ActorId);
        if (await command.ExecuteScalarAsync(ct) is not string recipient)
            throw new ArgumentException("Verify your email address before sending a test.");
        await using var throttle = new NpgsqlCommand("""
            SELECT 1 FROM email_outbox WHERE organization_id=@org AND workspace_id=@work AND target_id=@actor
                AND template='test' AND created_at>@since LIMIT 1
            """, connection, tx);
        Scope(throttle, actor.Scope);
        throttle.Parameters.AddWithValue("actor", actor.ActorId);
        throttle.Parameters.AddWithValue("since", now.AddMinutes(-1));
        if (await throttle.ExecuteScalarAsync(ct) is not null) throw new IdentityConflictException();
        var result = await writer.EnqueueAsync(connection, tx, actor, actor.ActorId, recipient, "test",
            EmailTemplates.Test(), now, now.AddHours(1), null, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private IQueryable<EmailDelivery> Scoped(SessionPrincipal actor) => db.Database.SqlQueryRaw<EmailDelivery>("""
        SELECT id AS "Id",template AS "Template",recipient AS "Recipient",status AS "Status",attempts AS "Attempts",
          created_at AS "CreatedAt",created_by AS "CreatedBy",updated_at AS "UpdatedAt",updated_by AS "UpdatedBy",
          version AS "Version" FROM email_outbox WHERE organization_id=@email_org AND workspace_id=@email_work
        """, new NpgsqlParameter("email_org", actor.Scope.OrganizationId), new NpgsqlParameter("email_work", actor.Scope.WorkspaceId));

    public Task<EmailDelivery?> FindAsync(SessionPrincipal actor, Guid id, CancellationToken ct)
    {
        RequireAdmin(actor);
        return Scoped(actor).SingleOrDefaultAsync(x => x.Id == id, ct);
    }

    public async Task<PageResult<EmailDelivery>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct)
    {
        RequireAdmin(actor);
        var q = filters.Query;
        var all = Scoped(actor);
        var rows = all;
        if (q.Search?.ToLowerInvariant() is { } search)
            rows = rows.Where(x => x.Recipient.ToLower().Contains(search) || x.Template.Contains(search));
        if (filters.Status is { } status)
        {
            if (status is not ("queued" or "sent" or "failed" or "expired")) throw new ArgumentException("Invalid delivery status.");
            rows = rows.Where(x => x.Status == status);
        }
        if (q.Audit.Created?.From is { } cf) rows = rows.Where(x => x.CreatedAt >= cf);
        if (q.Audit.Created?.ToExclusive is { } ce) rows = rows.Where(x => x.CreatedAt < ce);
        if (q.Audit.Updated?.From is { } uf) rows = rows.Where(x => x.UpdatedAt >= uf);
        if (q.Audit.Updated?.ToExclusive is { } ue) rows = rows.Where(x => x.UpdatedAt < ue);
        if (q.Audit.CreatedBy is { } cb) rows = rows.Where(x => x.CreatedBy == cb);
        if (q.Audit.UpdatedBy is { } ub) rows = rows.Where(x => x.UpdatedBy == ub);
        IOrderedQueryable<EmailDelivery> Sort<T>(System.Linq.Expressions.Expression<Func<EmailDelivery,T>> key) =>
            (q.Descending ? rows.OrderByDescending(key) : rows.OrderBy(key)).ThenBy(x => x.Id);
        var ordered = filters.SortBy switch
        {
            null or "createdAt" => Sort(x => x.CreatedAt),
            "updatedAt" => Sort(x => x.UpdatedAt), "createdBy" => Sort(x => x.CreatedBy), "updatedBy" => Sort(x => x.UpdatedBy),
            "recipient" => Sort(x => x.Recipient), "template" => Sort(x => x.Template), "status" => Sort(x => x.Status),
            "attempts" => Sort(x => x.Attempts), _ => throw new ArgumentException("Invalid sort field.")
        };
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var total = await all.LongCountAsync(ct);
        var count = await rows.LongCountAsync(ct);
        var page = await ordered.Skip(q.Offset).Take(q.PageSize).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new PageResult<EmailDelivery>(page, q.Page, q.PageSize, count, total);
    }
}
