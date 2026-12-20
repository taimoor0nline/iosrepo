using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Edge;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using static Robotics.Infrastructure.Identity.PostgresLocalIdentity;

namespace Robotics.Infrastructure.Edge;

public sealed class PostgresEdgeRegistry(NpgsqlDataSource source, RegistryDbContext db, TimeProvider clock) : IEdgeRegistry
{
    private readonly IdentityWrite writes = new(source, clock);

    private IQueryable<EdgeEntry> Rows(RecordScope scope) => db.Database.SqlQueryRaw<EdgeEntry>("""
        SELECT e.id AS "Id", e.code AS "Code", e.name AS "Name", e.site_id AS "SiteId", s.name AS "SiteName",
          CASE WHEN c.state IS NULL THEN 'unprovisioned'
               WHEN c.state='pending' AND c.enrollment_expires_at<=@time THEN 'expired' ELSE c.state END AS "Lifecycle",
          CASE WHEN c.state IS DISTINCT FROM 'active' OR c.last_seen_at IS NULL THEN 'never'
               WHEN c.last_seen_at < @stale THEN 'offline' ELSE 'online' END AS "Connection",
          c.last_seen_at AS "LastSeenAt",c.sampled_at AS "SampledAt",c.quality AS "Quality",c.device_status AS "DeviceStatus",
          e.created_by AS "CreatedBy",e.created_at AS "CreatedAt",e.updated_by AS "UpdatedBy",
          e.updated_at AS "UpdatedAt",e.version AS "Version"
        FROM edges e
        JOIN sites s ON (s.organization_id,s.workspace_id,s.id)=(e.organization_id,e.workspace_id,e.site_id)
        LEFT JOIN edge_credentials c ON (c.organization_id,c.workspace_id,c.edge_id)=(e.organization_id,e.workspace_id,e.id)
        WHERE e.organization_id=@org AND e.workspace_id=@work
        """, new NpgsqlParameter("org", scope.OrganizationId), new NpgsqlParameter("work", scope.WorkspaceId),
        new NpgsqlParameter("time", clock.GetUtcNow()), new NpgsqlParameter("stale", clock.GetUtcNow().AddSeconds(-90)));

    public Task<EdgeEntry?> FindAsync(RecordScope scope, Guid id, CancellationToken ct) =>
        Rows(scope).SingleOrDefaultAsync(x => x.Id == id, ct);

    public async Task<PageResult<EdgeEntry>> ListAsync(RecordScope scope, DirectoryFilters filters, CancellationToken ct)
    {
        var scoped = Rows(scope);
        var filtered = filters.Edges(scoped);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var all = await scoped.LongCountAsync(ct);
        var count = await filtered.LongCountAsync(ct);
        var rows = await filtered.Skip(filters.Query.Offset).Take(filters.Query.PageSize).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        return new(rows, filters.Query.Page, filters.Query.PageSize, count, all);
    }

    private static string NewSecret(string prefix) => prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    internal static byte[]? Digest(string? secret, string prefix)
    {
        if (secret is null || secret.Length != 67 || !secret.StartsWith(prefix, StringComparison.Ordinal) ||
            secret.AsSpan(3).ContainsAnyExcept("0123456789abcdef")) return null;
        return SHA256.HashData(Encoding.ASCII.GetBytes(secret));
    }

    private static async Task SetCredential(NpgsqlConnection c, NpgsqlTransaction tx, SessionPrincipal actor,
        Guid id, string? code, DateTimeOffset expiry, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO edge_credentials(edge_id,organization_id,workspace_id,generation,state,enrollment_digest,enrollment_expires_at)
            VALUES (@id,@org,@work,1,@state,@digest,@expiry)
            ON CONFLICT(edge_id) DO UPDATE SET generation=edge_credentials.generation+1,state=excluded.state,
                enrollment_digest=excluded.enrollment_digest,enrollment_expires_at=excluded.enrollment_expires_at,
                device_digest=NULL,last_sequence=0,last_seen_at=NULL,sampled_at=NULL,quality=NULL,device_status=NULL
            WHERE (edge_credentials.organization_id,edge_credentials.workspace_id)=(excluded.organization_id,excluded.workspace_id)
            """, c, tx);
        Scope(cmd, actor.Scope);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("state", code is null ? "revoked" : "pending");
        cmd.Parameters.AddWithValue("digest", NpgsqlTypes.NpgsqlDbType.Bytea, (object?)Digest(code, "ae_") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("expiry", NpgsqlTypes.NpgsqlDbType.TimestampTz, code is null ? DBNull.Value : expiry);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new KeyNotFoundException();
    }

    public async Task<EdgeEnrollment> CreateAsync(SessionPrincipal principal, CreateEdge request, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var name = IdentityRules.Name(request.Name);
        var code = IdentityRules.Name(request.Code, 64);
        if (request.SiteId == Guid.Empty) throw new ArgumentException("A site is required.");
        var secret = NewSecret("ae_");
        DateTimeOffset expires = default;
        var saved = await writes.ExecuteAsync(principal, id, async (c, tx, now, next) =>
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO edges(id,organization_id,workspace_id,site_id,code,name,created_by,updated_by,created_at,updated_at,version)
                SELECT @id,@org,@work,s.id,@code,@name,@actor,@actor,@now,@now,@next
                FROM sites s WHERE s.id=@site AND s.organization_id=@org AND s.workspace_id=@work
                """, c, tx);
            IdentityWrite.Bind(cmd, principal, id, now, next);
            cmd.Parameters.AddWithValue("site", request.SiteId);
            cmd.Parameters.AddWithValue("name", name); cmd.Parameters.AddWithValue("code", code);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new KeyNotFoundException();
            expires = now.AddMinutes(10);
            await SetCredential(c, tx, principal, id, secret, expires, ct);
            return "edge.enrollment.issued";
        }, ct);
        return new(id, saved.Version, secret, expires);
    }

    private async Task UpdateVersion(NpgsqlConnection c, NpgsqlTransaction tx, SessionPrincipal actor,
        Guid id, Guid expected, DateTimeOffset now, Guid next, string? name, CancellationToken ct)
    {
        if (expected == Guid.Empty) throw new ArgumentException("A version is required.");
        await using var cmd = new NpgsqlCommand("""
            UPDATE edges SET updated_by=@actor,updated_at=@now,version=@next,name=COALESCE(@name,name)
            WHERE organization_id=@org AND workspace_id=@work AND id=@id AND version=@expected
            """, c, tx);
        IdentityWrite.Bind(cmd, actor, id, now, next);
        cmd.Parameters.AddWithValue("expected", expected);
        cmd.Parameters.AddWithValue("name", NpgsqlTypes.NpgsqlDbType.Text, (object?)name ?? DBNull.Value);
        if (await cmd.ExecuteNonQueryAsync(ct) == 1) return;
        await using var exists = new NpgsqlCommand("SELECT 1 FROM edges WHERE organization_id=@org AND workspace_id=@work AND id=@id", c, tx);
        Scope(exists, actor.Scope); exists.Parameters.AddWithValue("id", id);
        if (await exists.ExecuteScalarAsync(ct) is null) throw new KeyNotFoundException();
        throw new RecordVersionConflictException();
    }

    public Task<SavedIdentity> RenameAsync(SessionPrincipal principal, Guid id, EditEdge request, CancellationToken ct)
    {
        var name = IdentityRules.Name(request.Name);
        return writes.ExecuteAsync(principal, id, async (c, tx, now, next) =>
        {
            await UpdateVersion(c, tx, principal, id, request.Version, now, next, name, ct);
            return "edge.renamed";
        }, ct);
    }

    public async Task<EdgeEnrollment> RenewAsync(SessionPrincipal principal, Guid id, EdgeVersion request, CancellationToken ct)
    {
        var secret = NewSecret("ae_");
        DateTimeOffset expires = default;
        var saved = await writes.ExecuteAsync(principal, id, async (c, tx, now, next) =>
        {
            await UpdateVersion(c, tx, principal, id, request.Version, now, next, null, ct);
            expires = now.AddMinutes(10);
            await SetCredential(c, tx, principal, id, secret, expires, ct);
            return "edge.enrollment.renewed";
        }, ct);
        return new(id, saved.Version, secret, expires);
    }

    public Task<SavedIdentity> RevokeAsync(SessionPrincipal principal, Guid id, EdgeVersion request, CancellationToken ct) =>
        writes.ExecuteAsync(principal, id, async (c, tx, now, next) =>
        {
            await UpdateVersion(c, tx, principal, id, request.Version, now, next, null, ct);
            await SetCredential(c, tx, principal, id, null, now, ct);
            return "edge.revoked";
        }, ct);

    public async Task<EnrolledDevice?> EnrollAsync(string? code, CancellationToken ct)
    {
        if (Digest(code, "ae_") is not { } digest) return null;
        var secret = NewSecret("ad_");
        await using var c = await source.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE edge_credentials c SET state='active',enrollment_digest=NULL,enrollment_expires_at=NULL,device_digest=@token
            FROM edges e WHERE c.edge_id=e.id AND c.state='pending' AND c.enrollment_digest=@digest AND c.enrollment_expires_at>@now
            RETURNING c.edge_id,c.organization_id,c.workspace_id,e.site_id,c.generation
            """, c, tx);
        cmd.Parameters.AddWithValue("digest", digest);
        cmd.Parameters.AddWithValue("token", Digest(secret, "ad_")!);
        cmd.Parameters.AddWithValue("now", clock.GetUtcNow());
        DeviceIdentity identity;
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return null;
            identity = ReadIdentity(reader);
        }
        await RecordEvent(c, tx, new(identity.OrganizationId, identity.WorkspaceId), identity.DeviceId,
            identity.DeviceId, "edge.enrolled", clock.GetUtcNow(), ct);
        await tx.CommitAsync(ct);
        return new(identity.DeviceId, identity.OrganizationId, identity.WorkspaceId, identity.SiteId, identity.Generation, secret);
    }

    private static DeviceIdentity ReadIdentity(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetInt32(4));

    public async Task<DeviceIdentity?> AuthenticateAsync(string? token, CancellationToken ct)
    {
        if (Digest(token, "ad_") is not { } digest) return null;
        await using var cmd = source.CreateCommand("""
            SELECT c.edge_id,c.organization_id,c.workspace_id,e.site_id,c.generation
            FROM edge_credentials c JOIN edges e ON e.id=c.edge_id
            WHERE c.state='active' AND c.device_digest=@digest
            """);
        cmd.Parameters.AddWithValue("digest", digest);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadIdentity(reader) : null;
    }

    public async Task<HeartbeatResult> HeartbeatAsync(string? token, EdgeHeartbeat heartbeat, CancellationToken ct)
    {
        if (Digest(token, "ad_") is not { } digest || await AuthenticateAsync(token, ct) is null)
            return HeartbeatResult.Unauthorized;
        var now = clock.GetUtcNow();
        if (heartbeat.Sequence <= 0 || heartbeat.SampledAt < now.AddHours(-24) || heartbeat.SampledAt > now.AddMinutes(5) ||
            heartbeat.Quality is not ("good" or "uncertain" or "bad") || heartbeat.Status is not ("ready" or "degraded"))
            throw new ArgumentException("Invalid heartbeat envelope.");
        await using var cmd = source.CreateCommand("""
            UPDATE edge_credentials SET last_sequence=@sequence,last_seen_at=@now,sampled_at=@sampled,
                quality=@quality,device_status=@status
            WHERE state='active' AND device_digest=@digest AND last_sequence<@sequence
            """);
        cmd.Parameters.AddWithValue("sequence", heartbeat.Sequence); cmd.Parameters.AddWithValue("now", now);
        cmd.Parameters.AddWithValue("sampled", heartbeat.SampledAt.ToUniversalTime());
        cmd.Parameters.AddWithValue("quality", heartbeat.Quality);cmd.Parameters.AddWithValue("status", heartbeat.Status);
        cmd.Parameters.AddWithValue("digest", digest);
        if (await cmd.ExecuteNonQueryAsync(ct) == 1) return HeartbeatResult.Accepted;
        return await AuthenticateAsync(token, ct) is null ? HeartbeatResult.Unauthorized : HeartbeatResult.Conflict;
    }
}
