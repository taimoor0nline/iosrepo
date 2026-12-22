using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Application.Operations;

namespace Robotics.Infrastructure.Operations;

public sealed class PostgresAuditExport(NpgsqlDataSource source, AuditExportSettings settings, TimeProvider clock) : IAuditExport
{
    public const int MaxEvents = 1000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AuditExportEnvelope> ExportAsync(SessionPrincipal actor, AuditExportRequest request, CancellationToken ct)
    {
        OperationsAccess.RequireHumanAdministrator(actor);
        var from = UsageReconciliationRules.ParseDay(request.From);
        var to = UsageReconciliationRules.ParseDay(request.To);
        var now = clock.GetUtcNow();
        if (from > to || to.DayNumber - from.DayNumber >= 31 || to > DateOnly.FromDateTime(now.UtcDateTime) ||
            to == DateOnly.MaxValue)
            throw new ArgumentException("Export requires one to thirty-one inclusive UTC days, ending no later than today.");
        if (!settings.Enabled) throw new AuditExportUnavailableException();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var token = deadline.Token;
            using var signer = await LoadSignerAsync(settings.SigningKeyFile!, token);
            await using var connection = await source.OpenConnectionAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
            List<ExportedAuditEvent> events = [];
            await using (var command = new NpgsqlCommand("""
                SELECT kind,id,actor_id,target_id,target_type,action,occurred_at,correlation_id
                FROM (
                  (SELECT 'identity' AS kind,id,actor_id,target_id,NULL::text AS target_type,action,occurred_at,correlation_id
                   FROM identity_events WHERE organization_id=@org AND workspace_id=@work AND occurred_at>=@from AND occurred_at<@to
                   ORDER BY occurred_at,id LIMIT @limit)
                  UNION ALL
                  (SELECT 'registry' AS kind,id,actor_id,target_id,target_type,action,occurred_at,correlation_id
                   FROM registry_audit_events WHERE organization_id=@org AND workspace_id=@work AND occurred_at>=@from AND occurred_at<@to
                   ORDER BY occurred_at,id LIMIT @limit)
                ) events ORDER BY occurred_at,kind,id LIMIT @limit
                """, connection, transaction))
            {
                command.CommandTimeout = 5;
                Scope(command, actor);
                command.Parameters.AddWithValue("from", from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                command.Parameters.AddWithValue("to", to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                command.Parameters.AddWithValue("limit", MaxEvents + 1);
                await using var row = await command.ExecuteReaderAsync(token);
                while (await row.ReadAsync(token))
                {
                    if (events.Count == MaxEvents) throw new AuditExportLimitException();
                    events.Add(new(row.GetString(0), row.GetGuid(1), row.IsDBNull(2) ? null : row.GetGuid(2),
                        row.IsDBNull(3) ? null : row.GetGuid(3), row.IsDBNull(4) ? null : row.GetString(4),
                        row.GetString(5), row.GetFieldValue<DateTimeOffset>(6), row.GetGuid(7)));
                }
            }
            var exportId = Guid.NewGuid();
            var exportedAt = clock.GetUtcNow();
            var payload = JsonSerializer.SerializeToUtf8Bytes(new AuditExportPayload(1, exportId, actor.Scope.OrganizationId,
                actor.Scope.WorkspaceId, actor.ActorId, exportedAt, from, to, events), Json);
            var signature = signer.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            var keyId = Convert.ToHexStringLower(SHA256.HashData(signer.ExportSubjectPublicKeyInfo()));

            // Record the successful export in the existing immutable audit history.
            // The audit event occurs after the export snapshot, not inside it.
            await using (var audit = new NpgsqlCommand("""
                INSERT INTO identity_events(id,organization_id,workspace_id,actor_id,target_id,action,occurred_at,correlation_id)
                VALUES (@id,@org,@work,@actor,@id,'audit.export',@now,@id)
                """, connection, transaction))
            {
                audit.CommandTimeout = 5;
                Scope(audit, actor);
                audit.Parameters.AddWithValue("id", exportId);
                audit.Parameters.AddWithValue("actor", actor.ActorId);
                audit.Parameters.AddWithValue("now", exportedAt);
                await audit.ExecuteNonQueryAsync(token);
            }
            await transaction.CommitAsync(token);
            return new(1, "ECDSA-P256-SHA256-DER", keyId, Convert.ToBase64String(payload), Convert.ToBase64String(signature));
        }
        catch (Exception error) when (error is CryptographicException or DecoderFallbackException or FormatException or IOException or UnauthorizedAccessException or
            TimeoutException or NpgsqlException || error is OperationCanceledException && !ct.IsCancellationRequested)
        { throw new AuditExportUnavailableException(); }
    }

    private static void Scope(NpgsqlCommand command, SessionPrincipal actor)
    {
        command.Parameters.AddWithValue("org", actor.Scope.OrganizationId);
        command.Parameters.AddWithValue("work", actor.Scope.WorkspaceId);
    }

    private static async Task<ECDsa> LoadSignerAsync(string path, CancellationToken ct)
    {
        // Mount or provision the key as a private regular file accessible only to the service.
        // On Windows the deployment operator must additionally enforce the private ACL.
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(path);
            if ((mode & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite)) != 0 ||
                (mode & UnixFileMode.UserRead) == 0)
                throw new CryptographicException("Invalid signing key permissions.");
        }
        var file = new FileInfo(path);
        if ((file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 || file.Length is < 1 or > 4096)
            throw new CryptographicException("Expected a private regular key file.");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, useAsync: true);
        if (stream.Length is < 1 or > 4096) throw new CryptographicException("Invalid key size.");
        var bytes = new byte[(int)stream.Length];
        var chars = new char[bytes.Length];
        var signer = ECDsa.Create();
        try
        {
            await stream.ReadExactlyAsync(bytes, ct);
            if (stream.ReadByte() != -1) throw new CryptographicException("Signing key changed.");
            var count = new UTF8Encoding(false, true).GetChars(bytes, chars);
            signer.ImportFromPem(chars.AsSpan(0, count));
            if (signer.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                throw new CryptographicException("Expected a P-256 key.");
            return signer;
        }
        catch { signer.Dispose(); throw; }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Array.Clear(chars);
        }
    }
}
