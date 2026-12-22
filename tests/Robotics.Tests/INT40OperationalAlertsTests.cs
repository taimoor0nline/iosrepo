#nullable enable
using Npgsql;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Application.Operations;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Email;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Integrations;
using Robotics.Infrastructure.Operations;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Robotics.Tests;

public sealed class INT40OperationalAlertsTests
{
    private const string Route = "/api/v1/workspace/operational-alerts";

    [Fact]
    public async Task Http_policy_is_disabled_by_default_and_requires_workspace_admin()
    {
        await using var h = await IdentityHarness.CreateAsync(true);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Route)).StatusCode);
        using var read = await h.Client.GetAsync(Route);
        read.EnsureSuccessStatusCode();
        Assert.Equal("no-store", read.Headers.CacheControl!.ToString());
        var status = (await read.Content.ReadFromJsonAsync<OperationalAlertStatus>())!;
        Assert.False(status.WorkerEnabled);
        Assert.False(status.Enabled);
        Assert.False(status.EmailEnabled);
        Assert.Null(status.Version);
        Assert.Empty(status.Lanes);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await h.Client.PutAsJsonAsync(Route, new OperationalAlertRequest(true, null))).StatusCode);
        foreach (var body in new[] { "{\"enabled\":false,\"enabled\":true}", "{\"enabled\":\"yes\"}", "{\"version\":null}",
            "{\"enabled\":false,\"workspaceId\":\"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa\"}" })
        {
            using var malformed = await h.Client.PutAsync(Route, new StringContent(body, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        }
        var role = (await (await h.Client.PostAsJsonAsync("/api/v1/identity/roles",
            new CreateRole("Reader", [Permissions.RegistryRead]))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        (await h.Client.PostAsJsonAsync("/api/v1/identity/users",
            new CreateUser("reader40", "Reader", IdentityHarness.AdminPassword, role.Id))).EnsureSuccessStatusCode();
        var login = (await (await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new { username = "reader40", password = IdentityHarness.AdminPassword })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
        using var denied = new HttpRequestMessage(HttpMethod.Get, Route);
        denied.Headers.Authorization = new("Bearer", login.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.SendAsync(denied)).StatusCode);
    }

    [Fact]
    public async Task Due_checks_deduplicate_and_escalate_once_then_clear_with_recovery_and_expire_obsolete_mail()
    {
        await using var h = await IdentityHarness.CreateAsync(true);
        var actor = (await new PostgresLocalIdentity(h.Source, TimeProvider.System)
            .AuthenticateAsync(h.Client.DefaultRequestHeaders.Authorization!.Parameter))!;
        var clock = new FixtureClock();
        var settings = new OperationalAlertSettings { Enabled = true, IntervalMinutes = 1, EscalationMinutes = 2 };
        var smtp = new SmtpSettings { Enabled = true, Host = "127.0.0.1", Sender = "sender@example.invalid",
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };
        var protect = new EmailPayloadProtection(smtp);
        var writer = new EmailOutboxWriter(smtp, protect);
        var commercial = new FixtureCommercial();
        var integration = new CommercialSettings();
        using var http = new HttpClient();
        var delivery = new PostgresCommercialUsageDelivery(h.Source, integration,
            new CorePlatformProductClient(http, integration, clock), clock);
        var evidence = new PostgresProviderRecovery(h.Source, new(), integration, commercial, delivery, new FixtureSimvora(), clock);
        var alerts = new PostgresOperationalAlerts(h.Source, settings, writer, evidence, clock);
        await Assert.ThrowsAsync<OperationalAlertRecipientUnavailableException>(() => alerts.ConfigureAsync(actor, new(true, null), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => alerts.ReadAsync(actor with { IsPartner = true }, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => alerts.ConfigureAsync(actor with { IsService = true }, new(true, null), default));
        await Verify(h, "admin@example.invalid");
        var enabled = await alerts.ConfigureAsync(actor, new(true, null), default);
        Assert.True(enabled.Enabled);
        Assert.True(enabled.RecipientAvailable);
        Assert.Equal(actor.ActorId, enabled.RecipientId);
        await Assert.ThrowsAsync<RecordVersionConflictException>(() => alerts.ConfigureAsync(actor, new(false, null), default));

        // Competing workers claim a due workspace once. The provider fixture returns unavailable.
        var runs = await Task.WhenAll(alerts.RunOneAsync(default), alerts.RunOneAsync(default));
        Assert.Single(runs, x => x);
        var state = await alerts.ReadAsync(actor, default);
        var incident = Assert.Single(state.Lanes, x => x.IncidentId is not null);
        Assert.Equal("coreplatform", incident.Category);
        Assert.Equal("unavailable", incident.Evidence);
        Assert.NotNull(incident.InitialEmailId);
        Assert.Null(incident.EscalationEmailId);
        Assert.Equal(1L, await Count(h, "SELECT count(*) FROM email_outbox WHERE template='operational-alert' AND created_by IS NULL"));
        Assert.Equal(1L, await Count(h, "SELECT count(*) FROM identity_events WHERE action='alerts.coreplatform.opened' AND actor_id IS NULL"));
        Assert.False(await alerts.RunOneAsync(default));
        var transport = new Capture();
        var dispatch = new EmailDispatcher(h.Source, protect, transport, clock, settings);
        Assert.True(await dispatch.DispatchOneAsync(default));
        Assert.Single(transport.Messages);
        Assert.Equal("admin@example.invalid", transport.Messages[0].Recipient);
        Assert.Contains("not a safety alarm", transport.Messages[0].Content.Body);

        clock.Advance(1);
        Assert.True(await alerts.RunOneAsync(default));
        Assert.Equal(1L, await Count(h, "SELECT count(*) FROM email_outbox WHERE template='operational-alert'"));
        clock.Advance(1);
        Assert.True(await alerts.RunOneAsync(default));
        var escalated = (await alerts.ReadAsync(actor, default)).Lanes.Single(x => x.Category == "coreplatform");
        Assert.Equal(incident.IncidentId, escalated.IncidentId);
        Assert.NotNull(escalated.EscalationEmailId);
        clock.Advance(5);
        Assert.True(await alerts.RunOneAsync(default));
        Assert.Equal(2L, await Count(h, "SELECT count(*) FROM email_outbox WHERE template='operational-alert'"));
        Assert.Equal(1L, await Count(h, "SELECT count(*) FROM identity_events WHERE action='alerts.coreplatform.escalated'"));

        commercial.Healthy = true;
        clock.Advance(1);
        Assert.True(await alerts.RunOneAsync(default));
        var closed = (await alerts.ReadAsync(actor, default)).Lanes.Single(x => x.Category == "coreplatform");
        Assert.Equal(incident.IncidentId, closed.IncidentId);
        Assert.Equal("active", closed.Evidence);
        Assert.NotNull(closed.ClosedAt);
        Assert.True(await dispatch.DispatchOneAsync(default)); // Escalation became obsolete before delivery.
        Assert.Single(transport.Messages);
        Assert.Equal(1L, await Count(h, "SELECT count(*) FROM email_outbox WHERE status='expired'"));
        Assert.Equal(1L, await Count(h, "SELECT count(*) FROM identity_events WHERE action='alerts.coreplatform.cleared'"));

        commercial.Healthy = false;
        clock.Advance(1);
        Assert.True(await alerts.RunOneAsync(default));
        var reopened = (await alerts.ReadAsync(actor, default)).Lanes.Single(x => x.Category == "coreplatform");
        Assert.NotEqual(incident.IncidentId, reopened.IncidentId);
        Assert.NotNull(reopened.InitialEmailId);
        // A revoked verified address blocks already-queued and future mail.
        await Verify(h, null);
        Assert.True(await dispatch.DispatchOneAsync(default));
        Assert.Single(transport.Messages);
        clock.Advance(4);
        Assert.True(await alerts.RunOneAsync(default));
        var revoked = await alerts.ReadAsync(actor, default);
        Assert.False(revoked.RecipientAvailable);
        Assert.Null(revoked.Lanes.Single(x => x.Category == "coreplatform").EscalationEmailId);
        var foreign = await alerts.ReadAsync(actor with { Scope = new(Guid.NewGuid(), Guid.NewGuid()) }, default);
        Assert.False(foreign.Enabled);
        Assert.Empty(foreign.Lanes);
        var disabled = await alerts.ConfigureAsync(actor, new(false, revoked.Version), default);
        Assert.False(disabled.Enabled);
        Assert.Empty(disabled.Lanes);
        Assert.False(await alerts.RunOneAsync(default));
    }

    private static async Task Verify(IdentityHarness h, string? address)
    {
        var path = "/api/v1/email/recipients/" + h.AdminId;
        var current = (await h.Client.GetFromJsonAsync<VerifiedRecipient>(path))!;
        (await h.Client.PutAsJsonAsync(path, new SetRecipient(address, true, current.Version))).EnsureSuccessStatusCode();
    }
    private static async Task<long> Count(IdentityHarness h, string sql)
    {
        await using var command = h.Source.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync())!;
    }
    private sealed class FixtureClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public void Advance(int minutes) => now = now.AddMinutes(minutes);
        public override DateTimeOffset GetUtcNow() => now;
    }
    private sealed class FixtureCommercial : ICommercialStatus
    {
        public bool Healthy { get; set; }
        public Task<CommercialStatus> ReadAsync(RecordScope scope, CancellationToken ct) =>
            Task.FromResult(new CommercialStatus(Healthy ? "active" : "unavailable", null, null, null, null, null));
    }
    private sealed class FixtureSimvora : ISimvoraCatalog
    {
        public Task<SimvoraStatus> CapabilitiesAsync(RecordScope scope, CancellationToken ct) => Task.FromResult(new SimvoraStatus("disabled", false));
        public Task<SimvoraCatalogPage> ReadAsync(RecordScope scope, SimvoraQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task<SimvoraLaunch> LaunchAsync(RecordScope scope, Guid actorId, Guid simulatorReferenceId, CancellationToken ct) => throw new NotSupportedException();
        public Task<Robotics.Application.Assets.ValidatedResultManifest> ResultAsync(RecordScope scope, Guid actorId, SimvoraResultImport request, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Capture : IEmailTransport
    {
        public List<(string Recipient, EmailContent Content)> Messages { get; } = [];
        public Task SendAsync(string recipient, EmailContent message, CancellationToken ct)
        {
            Messages.Add((recipient, message));
            return Task.CompletedTask;
        }
    }
}
