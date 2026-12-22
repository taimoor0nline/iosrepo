#nullable enable
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Application.Operations;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Integrations;
using Robotics.Infrastructure.Operations;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Robotics.Tests;

public sealed class INT39OperationsTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static string Day => DateOnly.FromDateTime(Now.UtcDateTime).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Scoped_http_export_verifies_against_independent_key_and_records_export_event()
    {
        var path = Path.GetTempFileName();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            await PrivateKeyAsync(path, key);
            await using var h = await IdentityHarness.CreateAsync(true, "--AuditExport:SigningKeyFile=" + path);
            var other = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
            var ownEvent = Guid.NewGuid();
            var foreignEvent = Guid.NewGuid();
            await SeedAudit(h.Source, h.Scope, ownEvent);
            await SeedAudit(h.Source, other, foreignEvent);
            var request = new AuditExportRequest(Day, Day);
            using var unauth = await h.Anonymous.PostAsJsonAsync("/api/v1/workspace/audit-export", request);
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            using (var injected = await h.Client.PostAsJsonAsync("/api/v1/workspace/audit-export",
                new { from = Day, to = Day, workspaceId = other.WorkspaceId }))
                Assert.Equal(HttpStatusCode.BadRequest, injected.StatusCode);
            using (var created = await h.Client.PostAsJsonAsync("/api/v1/workspace/sites", new { code = "AUD", name = "Audit fixture" }))
            {
                created.EnsureSuccessStatusCode();
                var site = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
                using var asset = await h.Client.PostAsJsonAsync("/api/v1/assets", new { siteId = site, code = "AUD", name = "Audit fixture", status = "planned" });
                asset.EnsureSuccessStatusCode();
            }
            var envelope = await Export(h.Client, request);
            Assert.Equal("ECDSA-P256-SHA256-DER", envelope.Algorithm);
            using var verifier = ECDsa.Create();
            verifier.ImportFromPem(key.ExportSubjectPublicKeyInfoPem());
            var bytes = Convert.FromBase64String(envelope.Payload);
            var signature = Convert.FromBase64String(envelope.Signature);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(verifier.ExportSubjectPublicKeyInfo())), envelope.KeyId);
            Assert.True(verifier.VerifyData(bytes, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
            var payload = JsonSerializer.Deserialize<AuditExportPayload>(bytes, Json)!;
            Assert.Equal(h.Scope.OrganizationId, payload.OrganizationId);
            Assert.Equal(h.Scope.WorkspaceId, payload.WorkspaceId);
            Assert.Equal(h.AdminId, payload.ExportedBy);
            Assert.Contains(payload.Events, e => e.Id == ownEvent);
            Assert.Contains(payload.Events, e => e.Source == "registry" && e.ActorId == h.AdminId);
            Assert.DoesNotContain(payload.Events, e => e.Id == foreignEvent || e.Id == payload.ExportId);
            bytes[0] ^= 1;
            Assert.False(verifier.VerifyData(bytes, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

            var next = JsonSerializer.Deserialize<AuditExportPayload>(Convert.FromBase64String((await Export(h.Client, request)).Payload), Json)!;
            Assert.Contains(next.Events, e => e.Id == payload.ExportId && e.Action == "audit.export" && e.ActorId == h.AdminId);
            var direct = new PostgresAuditExport(h.Source, new() { SigningKeyFile = path }, TimeProvider.System);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => direct.ExportAsync(Actor(h.Scope) with { IsService = true }, request, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => direct.ExportAsync(Actor(h.Scope) with { IsPartner = true }, request, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => direct.ExportAsync(Actor(h.Scope) with { Permissions = [Permissions.RegistryRead] }, request, default));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Invalid_or_oversized_exports_fail_closed_and_do_not_create_audit_receipts()
    {
        var path = Path.GetTempFileName();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            await PrivateKeyAsync(path, key);
            await using var db = await TestDatabase.CreateAsync();
            await using (var context = db.Open()) await context.Database.MigrateAsync();
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
            var principal = Actor(scope);
            var export = new PostgresAuditExport(source, new() { SigningKeyFile = path }, TimeProvider.System);
            var request = new AuditExportRequest(Day, Day);
            await Assert.ThrowsAsync<ArgumentException>(() => export.ExportAsync(principal, new("bad", Day), default));
            await Assert.ThrowsAsync<ArgumentException>(() => export.ExportAsync(principal, new("1900-01-01", Day), default));
            var disabled = new PostgresAuditExport(source, new(), TimeProvider.System);
            await Assert.ThrowsAsync<AuditExportUnavailableException>(() => disabled.ExportAsync(principal, request, default));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.GroupRead);
                await Assert.ThrowsAsync<AuditExportUnavailableException>(() => export.ExportAsync(principal, request, default));
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            await using var insert = source.CreateCommand("""
                INSERT INTO identity_events(id,organization_id,workspace_id,action,occurred_at,correlation_id)
                SELECT gen_random_uuid(),@org,@work,'fixture',@day,gen_random_uuid() FROM generate_series(1,1001)
                """);
            insert.Parameters.AddWithValue("org", scope.OrganizationId);
            insert.Parameters.AddWithValue("work", scope.WorkspaceId);
            insert.Parameters.AddWithValue("day", Now);
            await insert.ExecuteNonQueryAsync();
            await Assert.ThrowsAsync<AuditExportLimitException>(() => export.ExportAsync(principal, request, default));
            await using var count = source.CreateCommand("SELECT count(*) FROM identity_events WHERE action='audit.export'");
            Assert.Equal(0L, await count.ExecuteScalarAsync());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Provider_recovery_distinguishes_unavailable_from_disabled()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using (var context = db.Open()) await context.Database.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(db.ConnectionString);
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        // The configured provider is checked, not simply inferred from configuration.
        var provider = new FixtureCommercial();
        var simulator = new FixtureSimvora();
        var options = new CommercialSettings();
        using var client = new HttpClient();
        var fixedClock = new FixedClock();
        var delivery = new PostgresCommercialUsageDelivery(source, options,
            new CorePlatformProductClient(client, options, fixedClock), fixedClock);
        var service = new PostgresProviderRecovery(source, new(), options, provider, delivery, simulator, fixedClock);
        var first = await service.ReadAsync(Actor(scope), default);
        Assert.Equal("unavailable", first.CorePlatform.State);
        Assert.Equal("throttled", first.Simvora.State);
        Assert.Equal("disabled", first.Usage.Attention);
        Assert.Equal("disabled", first.Retention.Attention);
        Assert.False(first.AuditExportEnabled);
        provider.Recovered = simulator.Recovered = true;
        var next = await service.ReadAsync(Actor(scope), default);
        Assert.Equal("active", next.CorePlatform.State);
        Assert.Equal(Now, next.CorePlatform.VerifiedAt);
        Assert.Equal("available", next.Simvora.State);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ReadAsync(Actor(scope) with { IsPartner = true }, default));
    }

    [Fact]
    public async Task Recovery_reads_actual_scoped_receipts_and_overdue_retention_without_global_state()
    {
        var path = Path.GetTempFileName();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            await PrivateKeyAsync(path, key);
            await using var h = await IdentityHarness.CreateAsync(true, "--Edge:Enabled=true", "--Edge:SigningKeyPath=" + path);
            async Task<Guid> Create(string route, object body)
            {
                using var response = await h.Client.PostAsJsonAsync(route, body);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadFromJsonAsync<JsonElement>();
                return json.GetProperty("id").GetGuid();
            }
            var site = await Create("/api/v1/workspace/sites", new { code = "REC", name = "Fixture" });
            var asset = await Create("/api/v1/assets", new { siteId = site, code = "REC", name = "Fixture", status = "planned" });
            var gateway = await Create("/api/v1/edge-management", new { siteId = site, code = "REC", name = "Fixture" });
            var channel = await Create("/api/v1/channels", new { assetId = asset, gatewayId = gateway, code = "measured", name = "Capture",
                protocol = "mqtt", sourceRef = "sensor.real", unit = "Cel", sourceKind = "measured", minIntervalSeconds = 5 });
            var firstTenant = Guid.NewGuid();
            var other = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
            var otherTenant = Guid.NewGuid();
            const string metric = "axonforge.measured-capture";
            var eventId = Guid.NewGuid();
            await using (var cmd = h.Source.CreateCommand("""
                INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
                VALUES(@event,@org,@work,@actor,@asset,@channel,'measured',1,@now-interval '5 minutes');
                INSERT INTO capture_usage_delivery(event_id,tenant_id,metric_code,attempts,last_attempt_at)
                VALUES(@event,@tenant,@metric,1,@now-interval '2 minutes');
                INSERT INTO telemetry_retention(id,organization_id,workspace_id,channel_id,retention_days,enabled,created_by,created_at,updated_by,updated_at,version,schedule_enabled,next_scheduled_at)
                VALUES(gen_random_uuid(),@org,@work,@channel,8,true,@actor,@now,@actor,@now,gen_random_uuid(),true,@now-interval '10 minutes');
                """))
            {
                cmd.Parameters.AddWithValue("event", eventId);
                cmd.Parameters.AddWithValue("org", h.Scope.OrganizationId);
                cmd.Parameters.AddWithValue("work", h.Scope.WorkspaceId);
                cmd.Parameters.AddWithValue("actor", h.AdminId);
                cmd.Parameters.AddWithValue("asset", asset);
                cmd.Parameters.AddWithValue("channel", channel);
                cmd.Parameters.AddWithValue("tenant", firstTenant);
                cmd.Parameters.AddWithValue("metric", metric);
                cmd.Parameters.AddWithValue("now", Now);
                await cmd.ExecuteNonQueryAsync();
            }
            var options = new CommercialSettings
            {
                Enabled = true, UsageDeliveryEnabled = true, BaseUrl = "https://fixture.invalid", FeatureCode = "axonforge.capture",
                UsageStartUtc = Now.AddDays(-1), UsageMetricCode = metric,
                Mappings =
                [
                    new() { OrganizationId = h.Scope.OrganizationId, WorkspaceId = h.Scope.WorkspaceId, TenantId = firstTenant, KeyFile = path },
                    new() { OrganizationId = other.OrganizationId, WorkspaceId = other.WorkspaceId, TenantId = otherTenant, KeyFile = path }
                ]
            };
            using var client = new HttpClient();
            var clock = new FixedClock();
            var delivery = new PostgresCommercialUsageDelivery(h.Source, options, new CorePlatformProductClient(client, options, clock), clock);
            var service = new PostgresProviderRecovery(h.Source, new(), options, new FixtureCommercial(), delivery, new FixtureSimvora(), clock);
            var own = await service.ReadAsync(Actor(h.Scope), default);
            Assert.Equal(1L, own.Usage.Pending);
            Assert.Equal("retry-pending", own.Usage.Attention);
            Assert.NotNull(own.Usage.LastFailedPendingAt);
            Assert.Equal("overdue", own.Retention.Attention);
            var unrelated = await service.ReadAsync(Actor(other), default);
            Assert.Equal(0L, unrelated.Usage.Pending);
            Assert.Null(unrelated.Usage.LastAttemptAt);
            Assert.Equal("none", unrelated.Usage.Attention);
            Assert.Equal("disabled", unrelated.Retention.Attention);
            await using (var accept = h.Source.CreateCommand("UPDATE capture_usage_delivery SET accepted_at=@now WHERE event_id=@event"))
            {
                accept.Parameters.AddWithValue("now", Now);
                accept.Parameters.AddWithValue("event", eventId);
                await accept.ExecuteNonQueryAsync();
            }
            var recovered = await service.ReadAsync(Actor(h.Scope), default);
            Assert.Equal(1L, recovered.Usage.Accepted);
            Assert.Null(recovered.Usage.LastFailedPendingAt);
            Assert.NotNull(recovered.Usage.LastAcceptedAt);
            Assert.Equal("none", recovered.Usage.Attention);
        }
        finally { File.Delete(path); }
    }

    private static SessionPrincipal Actor(RecordScope scope) =>
        new(Guid.NewGuid(), Guid.NewGuid(), scope, "fixture", [Permissions.IdentityManage]);

    private static async Task<AuditExportEnvelope> Export(HttpClient client, AuditExportRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/workspace/audit-export", request);
        response.EnsureSuccessStatusCode();
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        return (await response.Content.ReadFromJsonAsync<AuditExportEnvelope>())!;
    }
    private static async Task PrivateKeyAsync(string path, ECDsa key)
    {
        await File.WriteAllTextAsync(path, key.ExportPkcs8PrivateKeyPem());
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
    private static async Task SeedAudit(NpgsqlDataSource source, RecordScope scope, Guid id)
    {
        await using var insert = source.CreateCommand("""
            INSERT INTO identity_events(id,organization_id,workspace_id,action,occurred_at,correlation_id)
            VALUES (@id,@org,@work,'fixture',@now,@id)
            """);
        insert.Parameters.AddWithValue("id", id);
        insert.Parameters.AddWithValue("org", scope.OrganizationId);
        insert.Parameters.AddWithValue("work", scope.WorkspaceId);
        insert.Parameters.AddWithValue("now", Now);
        await insert.ExecuteNonQueryAsync();
    }
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class FixtureCommercial : ICommercialStatus
    {
        public bool Recovered { get; set; }
        public Task<CommercialStatus> ReadAsync(RecordScope scope, CancellationToken ct) =>
            Task.FromResult(Recovered ? new CommercialStatus("active", "axonforge.capture", "active", 1, Now, Now.AddMinutes(1))
                : new CommercialStatus("unavailable", null, null, null, null, null));
    }
    private sealed class FixtureSimvora : ISimvoraCatalog
    {
        public bool Recovered { get; set; }
        public Task<SimvoraStatus> CapabilitiesAsync(RecordScope scope, CancellationToken ct) =>
            Recovered ? Task.FromResult(new SimvoraStatus("available", true)) : throw new SimvoraThrottledException(30);
        public Task<SimvoraCatalogPage> ReadAsync(RecordScope scope, SimvoraQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task<SimvoraLaunch> LaunchAsync(RecordScope scope, Guid actorId, Guid simulatorReferenceId, CancellationToken ct) => throw new NotSupportedException();
        public Task<Robotics.Application.Assets.ValidatedResultManifest> ResultAsync(RecordScope scope, Guid actorId, SimvoraResultImport request, CancellationToken ct) => throw new NotSupportedException();
    }
}
