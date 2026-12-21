using System.Net;
using System.Security.Cryptography;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Robotics.Api;
using Robotics.Api.Contracts;
using Robotics.Application.Identity;
using Robotics.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Robotics.Application.Lists;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;
using Robotics.Infrastructure.Persistence;
using Xunit;

namespace Robotics.Tests;

public sealed class PostgresRegistryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Identity_schema_is_created_by_migrations()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name IN ('identity_accounts','identity_sessions','identity_roles','identity_events')", connection);
        Assert.Equal(4L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Administration_migration_preserves_an_existing_administrator_and_audit_history()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.GetService<IMigrator>().MigrateAsync("20261220000300_LocalIdentity");
        await using var source = NpgsqlDataSource.Create(database.ConnectionString);
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var identity = new PostgresLocalIdentity(source, new TestClock(Now));
        // Seed exactly the R03 schema, not a current application writing to an old database.
        // Preserve the deployed credential format so this remains an actual upgrade/login test.
        var actorId=Guid.NewGuid();
        var salt=RandomNumberGenerator.GetBytes(32);
        var hash=Rfc2898DeriveBytes.Pbkdf2(IdentityHarness.AdminPassword,salt,210_000,HashAlgorithmName.SHA512,64);
        await using (var legacy=source.CreateCommand("""
            INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES(@org,@work);
            INSERT INTO actors(organization_id,workspace_id,id,kind,display_name) VALUES(@org,@work,@actor,0,'Existing Administrator');
            INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,updated_by,updated_at,version)
                VALUES(@org,@work,@role,'Administrator',@permissions,@actor,@now,@actor,@now,gen_random_uuid());
            INSERT INTO identity_accounts(organization_id,workspace_id,id,username,password_hash,password_salt,role_id,enabled,
                created_by,created_at,updated_by,updated_at,version)
                VALUES(@org,@work,@actor,'existing',@hash,@salt,@role,true,@actor,@now,@actor,@now,gen_random_uuid());
            INSERT INTO identity_events(id,organization_id,workspace_id,actor_id,target_id,action,occurred_at,correlation_id)
                VALUES(gen_random_uuid(),@org,@work,@actor,@actor,'bootstrap',@now,gen_random_uuid());
            """))
        {
            legacy.Parameters.AddWithValue("org",scope.OrganizationId);legacy.Parameters.AddWithValue("work",scope.WorkspaceId);
            legacy.Parameters.AddWithValue("actor",actorId);legacy.Parameters.AddWithValue("role",Guid.NewGuid());
            legacy.Parameters.AddWithValue("permissions",new[] { Permissions.RegistryRead, Permissions.IdentityManage, Permissions.KinematicsUse });legacy.Parameters.AddWithValue("now",Now);
            legacy.Parameters.AddWithValue("hash",hash);legacy.Parameters.AddWithValue("salt",salt);
            await legacy.ExecuteNonQueryAsync();
        }

        await context.Database.MigrateAsync();
        var login = Assert.IsType<IssuedSession>(await identity.SignInAsync("existing", IdentityHarness.AdminPassword));
        var actor = Assert.IsType<SessionPrincipal>(await identity.AuthenticateAsync(login.Token));
        Assert.Equal(scope, actor.Scope);
        Assert.Equal(actorId, actor.ActorId);
        Assert.True(actor.HasPermission(Permissions.IdentityManage));
        Assert.True(actor.HasPermission(Permissions.EngineeringManage));
        Assert.True(actor.HasPermission(Permissions.AdvisoryManage));
        Assert.True(actor.HasPermission(Permissions.InvitationManage));
        Assert.False(actor.IsService);
        await using var audit = source.CreateCommand("SELECT actor_id FROM identity_events WHERE action='bootstrap'");
        Assert.Equal(actorId, (Guid)(await audit.ExecuteScalarAsync())!);
        await using var catalog=source.CreateCommand("SELECT name FROM workspace_catalog WHERE organization_id=@org AND workspace_id=@work");
        catalog.Parameters.AddWithValue("org",scope.OrganizationId);catalog.Parameters.AddWithValue("work",scope.WorkspaceId);
        Assert.Equal("Workspace "+scope.WorkspaceId.ToString()[..8],(string)await catalog.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Bootstrap_login_permissions_expiry_and_revocation_are_persisted()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(database.ConnectionString);
        var clock = new TestClock(Now);
        var identity = new PostgresLocalIdentity(source, clock);
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        const string password = "Test-long-passphrase-42";
        await identity.BootstrapAsync(scope, "Admin", "Administrator", password);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            identity.BootstrapAsync(new RecordScope(Guid.NewGuid(), Guid.NewGuid()), "other", "Other", password));
        Assert.Null(await identity.SignInAsync("unknown", password));
        Assert.Null(await identity.SignInAsync("admin", "wrong-password"));
        var issued = Assert.IsType<IssuedSession>(await identity.SignInAsync(" ADMIN ", password));
        Assert.Equal(Now.AddHours(8), issued.ExpiresAt);
        var principal = Assert.IsType<SessionPrincipal>(await identity.AuthenticateAsync(issued.Token));
        Assert.Equal(scope, principal.Scope);
        Assert.Equal("Administrator", principal.DisplayName);
        Assert.True(principal.HasPermission(Permissions.RegistryRead));
        Assert.False(principal.HasPermission("machine.actuation"));
        Assert.Null(await identity.AuthenticateAsync("invalid"));
        // Role permission changes must apply to already-issued sessions.
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using (var permissions = new NpgsqlCommand("UPDATE identity_roles SET permissions=ARRAY['kinematics.use']", connection))
            await permissions.ExecuteNonQueryAsync();
        var restricted = Assert.IsType<SessionPrincipal>(await identity.AuthenticateAsync(issued.Token));
        Assert.False(restricted.HasPermission(Permissions.RegistryRead));
        Assert.True(restricted.HasPermission(Permissions.KinematicsUse));
        // Only hashes are persisted, never the bearer secret.
        await using (var token = new NpgsqlCommand("SELECT encode(token_hash,'hex') FROM identity_sessions", connection))
            Assert.NotEqual(issued.Token, (string)(await token.ExecuteScalarAsync())!);
        await identity.RevokeAsync(principal);
        Assert.Null(await identity.AuthenticateAsync(issued.Token));
        var second = Assert.IsType<IssuedSession>(await identity.SignInAsync("admin", password));
        clock.UtcNow = Now.AddHours(8);
        Assert.Null(await identity.AuthenticateAsync(second.Token));
        var third = Assert.IsType<IssuedSession>(await identity.SignInAsync("admin", password));
        await using (var disable = new NpgsqlCommand("UPDATE identity_accounts SET enabled=false", connection))
            await disable.ExecuteNonQueryAsync();
        Assert.Null(await identity.AuthenticateAsync(third.Token));
        Assert.Null(await identity.SignInAsync("admin", password));
        await using (var audit = new NpgsqlCommand("SELECT count(*) FROM identity_events WHERE action='session.revoked'", connection))
            Assert.Equal(1L, (long)(await audit.ExecuteScalarAsync())!);
        await using (var audit = new NpgsqlCommand("SELECT count(*) FROM identity_events WHERE action='login.denied'", connection))
            Assert.Equal(3L, (long)(await audit.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Protected_http_routes_deny_anonymous_and_restricted_accounts_and_scope_asset_lists()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await db.Database.MigrateAsync();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var otherScope = new RecordScope(scope.OrganizationId, Guid.NewGuid());
        const string password = "Test-long-passphrase-42";
        await using var source = NpgsqlDataSource.Create(database.ConnectionString);
        await new PostgresLocalIdentity(source, TimeProvider.System).BootstrapAsync(scope, "manager", "Manager", password);

        var actor = await db.Actors.SingleAsync(x => x.WorkspaceId == scope.WorkspaceId);
        var site = new SiteRecord(Guid.NewGuid(), scope, "S-01", "Local", actor.Id, Now);
        var store = new RegistryStore(db);
        store.Add(scope, site);
        var local = new AssetRecord(Guid.NewGuid(), scope, site.Id, "LOCAL", "Local asset", AssetStatus.Active, actor.Id, Now);
        store.Add(scope, local);
        await store.SaveAsync(scope, Guid.NewGuid());
        var (otherActor, otherSite) = await SeedScope(db, otherScope);
        var hidden = new AssetRecord(Guid.NewGuid(), otherScope, otherSite, "HIDDEN", "Hidden asset", AssetStatus.Active, otherActor, Now);
        store.Add(otherScope, hidden);
        await store.SaveAsync(otherScope, Guid.NewGuid());

        await using var app = RoboticsWebApp.Build(["--ConnectionStrings:Registry=" + database.ConnectionString,
            "--environment=Production", "--urls=http://127.0.0.1:0"]);
        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/assets/")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/kinematics/forward",
                new { link1 = 1, link2 = 1, theta1 = 0, theta2 = 0 })).StatusCode);
            var denied = await client.PostAsJsonAsync("/api/v1/identity/login", new { username = "manager", password = "wrong" });
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            var login = await client.PostAsJsonAsync("/api/v1/identity/login", new { username = "manager", password });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Assert.True(login.Headers.CacheControl?.NoStore);
            var token = await login.Content.ReadFromJsonAsync<IssuedSession>();
            Assert.NotNull(token);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            var listResponse = await client.GetAsync("/api/v1/assets/?workspaceId=" + otherScope.WorkspaceId);
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            Assert.True(listResponse.Headers.CacheControl?.NoStore);
            var list = await listResponse.Content.ReadFromJsonAsync<AssetListResponse>();
            Assert.NotNull(list);
            Assert.Equal(local.Id, Assert.Single(list.Items).Id);
            Assert.Equal(1L, list.UnfilteredCount);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/assets/" + hidden.Id)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/assets/?pageSize=10000")).StatusCode);
            await using var connection = new NpgsqlConnection(database.ConnectionString);
            await connection.OpenAsync();
            await using (var permissions = new NpgsqlCommand("UPDATE identity_roles SET permissions=ARRAY['kinematics.use']", connection))
                await permissions.ExecuteNonQueryAsync();
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/assets/")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/identity/logout", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/identity/me")).StatusCode);
        }
        finally { await app.StopAsync(); }
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    [Fact]
    public async Task Empty_database_migrates_and_roundtrips_all_registry_models_and_lists()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var other = new RecordScope(scope.OrganizationId, Guid.NewGuid());
        var (actor, site) = await SeedScope(context, scope);
        var (otherActor, otherSite) = await SeedScope(context, other);
        var store = new RegistryStore(context);
        var first = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Pump A", AssetStatus.Active, actor, Now);
        var second = new AssetRecord(Guid.NewGuid(), scope, site, "A-02", "Pump B", AssetStatus.Planned, actor, Now);
        var hidden = new AssetRecord(Guid.NewGuid(), other, otherSite, "A-01", "Pump hidden", AssetStatus.Active, otherActor, Now);
        var profile = new EquipmentProfileRecord(Guid.NewGuid(), scope, first.Id, 1, "OEM profile", actor, Now);
        var edge = new EdgeRecord(Guid.NewGuid(), scope, site, "GW-01", "Gateway", actor, Now);

        store.Add(scope, first);
        store.Add(scope, second);
        store.Add(scope, profile);
        store.Add(scope, edge);
        var correlation = Guid.NewGuid();
        await store.SaveAsync(scope, correlation);
        store.Add(other, hidden);
        await store.SaveAsync(other, Guid.NewGuid());
        context.ChangeTracker.Clear();

        Assert.Null(await store.FindAsync<AssetRecord>(scope, hidden.Id));
        Assert.Equal("OEM profile", (await store.FindAsync<EquipmentProfileRecord>(scope, profile.Id))!.Name);
        Assert.Equal(site, (await store.FindAsync<EdgeRecord>(scope, edge.Id))!.SiteId);
        Assert.Equal("Site", (await store.FindAsync<SiteRecord>(scope, site))!.Name);
        Assert.Equal(4, await context.AuditEvents.CountAsync(x => x.CorrelationId == correlation));

        var reader = new AssetListReader(context);
        var page = await reader.ReadAsync(scope, new ListQuery(search: "Pump",
            audit: new AuditFilter(created: new DateRange(Now, Now.AddDays(1)), createdBy: actor)), status: AssetStatus.Active);
        Assert.Equal(2L, page.UnfilteredCount);
        Assert.Equal(1L, page.TotalCount);
        Assert.Equal(first.Id, Assert.Single(page.Items).Id);
        Assert.Equal(actor, Assert.Single(page.Items).CreatedBy);
        Assert.Empty((await reader.ReadAsync(scope, new ListQuery(page: 2))).Items);
        Assert.Empty((await reader.ReadAsync(scope, new ListQuery(search: "pump"))).Items);
        Assert.Throws<ArgumentException>(() => store.Add(scope, hidden));
    }

    [Fact]
    public async Task Upgrade_preserves_preexisting_data_and_adds_indexes()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.GetService<IMigrator>().MigrateAsync("20261220000100_RegistryBaseline");
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var (actor, site) = await SeedScope(context, scope);
        var asset = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Before upgrade", AssetStatus.Planned, actor, Now);
        var edge = new EdgeRecord(Guid.NewGuid(), scope, site, "LEGACY-GW", "Existing gateway", actor, Now);
        var profile = new EquipmentProfileRecord(Guid.NewGuid(),scope,asset.Id,1,"Legacy profile",actor,Now);
        var store = new RegistryStore(context);
        // The baseline predates location_id. Seed its exact schema rather than
        // writing the current EF model to an old database.
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO assets(id,organization_id,workspace_id,site_id,code,name,status,created_by,updated_by,created_at,updated_at,version)
            VALUES({asset.Id},{scope.OrganizationId},{scope.WorkspaceId},{site},{asset.Code},{asset.Name},{(int)asset.Status},{actor},{actor},{Now},{Now},{asset.Version})
            """);
        store.Add(scope, edge);
        store.Add(scope, profile);
        await store.SaveAsync(scope, Guid.NewGuid());
        context.ChangeTracker.Clear();
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        var migrations = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(context.Database.GetMigrations().ToArray(),migrations);
        Assert.Contains("20261221003500_ScopedReportingIndexes",migrations);
        Assert.Contains("20261221003600_PilotTransitions",migrations);
        Assert.Contains("20261221003700_OemProfileRevisions",migrations);
        Assert.Contains("20261220003000_ChecklistReuseLineage",migrations);
        Assert.Contains("20261220003100_ValidationTestCases",migrations);
        Assert.Contains("20261220003200_EvidenceStorageCapacity",migrations);
        Assert.Contains("20261220003300_LocalCaptureUsage",migrations);
        Assert.Contains("20261221003400_CommercialUsageDelivery",migrations);
        Assert.Contains("20261220002900_IndustryDocumentation",migrations);
        Assert.Contains("20261220002800_IndependentChecklistReview",migrations);
        Assert.Contains("20261220002700_ExternalInspectionProvenance",migrations);
        Assert.Contains("20261220002600_EquipmentProfileLineage",migrations);
        Assert.Contains("20261220002500_TelemetryCapacityIndex",migrations);
        Assert.Contains("20261220002400_FederatedRedemptions",migrations);
        Assert.Contains("20261220002300_PublicRecoveryAudit",migrations);
        Assert.Contains("20261220002200_ChannelTemplateLineage",migrations);
        Assert.Contains("20261220002100_StoredEvidenceArtifacts",migrations);
        Assert.Contains("20261220002000_ScheduledRetention",migrations);
        Assert.Contains("20261220001900_AssetLocationAssignment",migrations);
        Assert.Contains("20261220001000_EquipmentProfileApproval",migrations);
        Assert.Contains("20261220000900_ObservationHistory",migrations);
        Assert.Contains("20261220000800_ObservationChannels",migrations);
        Assert.Contains("20261220000700_EdgeLifecycle",migrations);
        Assert.Equal("Existing gateway", (await store.FindAsync<EdgeRecord>(scope, edge.Id))!.Name);
        Assert.Equal("Before upgrade", (await store.FindAsync<AssetRecord>(scope, asset.Id))!.Name);
        Assert.Equal("Legacy profile",(await store.FindAsync<EquipmentProfileRecord>(scope,profile.Id))!.Name);

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var legacyProfile=new NpgsqlCommand("SELECT lifecycle FROM equipment_profiles WHERE id=@id",connection);
        legacyProfile.Parameters.AddWithValue("id",profile.Id);
        Assert.Equal("draft",(string)(await legacyProfile.ExecuteScalarAsync())!);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_indexes WHERE schemaname='public' AND indexname='ix_assets_created_at'", connection);
        Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
        await using var credential = new NpgsqlCommand("SELECT count(*) FROM edge_credentials WHERE edge_id=@id", connection);
        credential.Parameters.AddWithValue("id",edge.Id);
        Assert.Equal(0L,(long)(await credential.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Database_rejects_duplicate_codes_and_cross_workspace_references()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var other = new RecordScope(scope.OrganizationId, Guid.NewGuid());
        var (actor, site) = await SeedScope(context, scope);
        var (otherActor, otherSite) = await SeedScope(context, other);
        var store = new RegistryStore(context);
        var parent = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Pump", AssetStatus.Active, actor, Now);
        store.Add(scope, parent);
        store.Add(scope, new EquipmentProfileRecord(Guid.NewGuid(), scope, parent.Id, 1, "Original", actor, Now));
        await store.SaveAsync(scope, Guid.NewGuid());

        store.Add(scope, new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Duplicate", AssetStatus.Active, actor, Now));
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)duplicate.InnerException!).SqlState);
        context.ChangeTracker.Clear();

        store.Add(scope, new AssetRecord(Guid.NewGuid(), scope, otherSite, "A-02", "Wrong site", AssetStatus.Active, actor, Now));
        var crossSite = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ((PostgresException)crossSite.InnerException!).SqlState);
        context.ChangeTracker.Clear();

        store.Add(scope, new EquipmentProfileRecord(Guid.NewGuid(), scope, parent.Id, 1, "Duplicate revision", actor, Now));
        var duplicateRevision = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)duplicateRevision.InnerException!).SqlState);
        context.ChangeTracker.Clear();

        store.Add(scope, new EdgeRecord(Guid.NewGuid(), scope, site, "GW-02", "Wrong actor", otherActor, Now));
        var crossActor = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveAsync(scope, Guid.NewGuid()));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ((PostgresException)crossActor.InnerException!).SqlState);
    }

    [Fact]
    public async Task List_filters_and_total_counts_apply_before_pagination_across_scopes()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var context = database.Open();
        await context.Database.MigrateAsync();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var otherOrganization = new RecordScope(Guid.NewGuid(), scope.WorkspaceId);
        var (actor, site) = await SeedScope(context, scope);
        var (otherActor, otherSite) = await SeedScope(context, otherOrganization);
        var store = new RegistryStore(context);
        for (var i = 1; i <= 15; i++)
        {
            var asset = new AssetRecord(Guid.NewGuid(), scope, site, $"A-{i:00}", "Pump",
                AssetStatus.Active, actor, Now.AddMinutes(i));
            if (i <= 12)
                asset.UpdateDetails("Pump", AssetStatus.Active, actor, Now.AddHours(1), asset.Version);
            store.Add(scope, asset);
        }
        await store.SaveAsync(scope, Guid.NewGuid());
        store.Add(otherOrganization, new AssetRecord(Guid.NewGuid(), otherOrganization, otherSite,
            "A-00", "Pump", AssetStatus.Active, otherActor, Now));
        await store.SaveAsync(otherOrganization, Guid.NewGuid());
        var reader = new AssetListReader(context);
        var query = new ListQuery(page: 2, pageSize: 10, search: "Pump", descending: true,
            audit: new AuditFilter(created: new DateRange(Now, Now.AddHours(1)),
                updated: new DateRange(Now.AddHours(1), Now.AddHours(2)), updatedBy: actor));
        var result = await reader.ReadAsync(scope, query, AssetSortField.Code, AssetStatus.Active);
        Assert.Equal(15L, result.UnfilteredCount);
        Assert.Equal(12L, result.TotalCount);
        Assert.Equal(new[] { "A-02", "A-01" }, result.Items.Select(x => x.Code).ToArray());
    }

    [Fact]
    public async Task Database_concurrency_rejects_two_simultaneous_edits_and_audits_only_success()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var setup = database.Open();
        await setup.Database.MigrateAsync();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        var (actor, site) = await SeedScope(setup, scope);
        var asset = new AssetRecord(Guid.NewGuid(), scope, site, "A-01", "Before", AssetStatus.Planned, actor, Now);
        var setupStore = new RegistryStore(setup);
        setupStore.Add(scope, asset);
        await setupStore.SaveAsync(scope, Guid.NewGuid());

        await using var one = database.Open();
        await using var two = database.Open();
        var first = new RegistryStore(one);
        var second = new RegistryStore(two);
        var a = (await first.FindAsync<AssetRecord>(scope, asset.Id))!;
        var b = (await second.FindAsync<AssetRecord>(scope, asset.Id))!;
        a.UpdateDetails("Winner", AssetStatus.Active, actor, Now.AddMinutes(1), a.Version);
        b.UpdateDetails("Stale", AssetStatus.Inactive, actor, Now.AddMinutes(1), b.Version);
        await first.SaveAsync(scope, Guid.NewGuid());
        await Assert.ThrowsAsync<RecordVersionConflictException>(() => second.SaveAsync(scope, Guid.NewGuid()));

        await using var check = database.Open();
        Assert.Equal("Winner", (await new RegistryStore(check).FindAsync<AssetRecord>(scope, asset.Id))!.Name);
        Assert.Equal(2, await check.AuditEvents.CountAsync(x => x.TargetId == asset.Id));
    }

    private static async Task<(Guid Actor, Guid Site)> SeedScope(RegistryDbContext context, RecordScope scope)
    {
        var actor = Guid.NewGuid();
        var site = new SiteRecord(Guid.NewGuid(), scope, "S-01", "Site", actor, Now);
        context.Workspaces.Add(new WorkspaceRecord(scope));
        context.Actors.Add(new ActorRecord(actor, scope, ActorKind.Service, "Test principal"));
        await context.SaveChangesAsync();
        var store = new RegistryStore(context);
        store.Add(scope, site);
        await store.SaveAsync(scope, Guid.NewGuid());
        return (actor, site.Id);
    }
}
