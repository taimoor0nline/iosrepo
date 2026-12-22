using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Integrations;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT33UsageDeliveryScopeTests
{
    [Fact]
    public async Task Independent_workspace_batches_preserve_scope_provider_identity_and_receipt_evidence()
    {
        var signing=Path.GetTempFileName();
        var firstKey=Path.GetTempFileName();
        var secondKey=Path.GetTempFileName();
        const string metric="axonforge.measured-capture";
        var now=DateTimeOffset.UtcNow;
        try
        {
            using(var ec=ECDsa.Create(ECCurve.NamedCurves.nistP256))
                await File.WriteAllTextAsync(signing,ec.ExportPkcs8PrivateKeyPem());
            await File.WriteAllTextAsync(firstKey,"sk_first_fixture_only");
            await File.WriteAllTextAsync(secondKey,"sk_second_fixture_only");
            await using var h=await IdentityHarness.CreateAsync(true,"--Edge:Enabled=true","--Edge:SigningKeyPath="+signing);

            // A second workspace of the same organization, plus a different
            // organization with no mapping, exercise both scope keys.
            var other=new RecordScope(h.Scope.OrganizationId,Guid.NewGuid());
            var unmapped=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
            var identity=new PostgresLocalIdentity(h.Source,TimeProvider.System);
            async Task<HttpClient> Provision(RecordScope scope,string username)
            {
                await identity.ProvisionAsync(scope,"Test organization","Workspace "+username,username,username,IdentityHarness.AdminPassword);
                var session=await identity.SignInAsync(username,IdentityHarness.AdminPassword);
                var api=new HttpClient{BaseAddress=h.Client.BaseAddress};
                api.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",session.Token);
                return api;
            }
            using var second=await Provision(other,"second");
            using var third=await Provision(unmapped,"third");

            async Task<Guid[]> Seed(RecordScope scope,HttpClient api,int count)
            {
                var me=await Read(await api.GetAsync("/api/v1/identity/me"));
                var actor=me.GetProperty("actorId").GetGuid();
                var site=(await Read(await api.PostAsJsonAsync("/api/v1/workspace/sites",new{code="INT",name="Fixture"}))).GetProperty("id").GetGuid();
                var asset=(await Read(await api.PostAsJsonAsync("/api/v1/assets",new{siteId=site,code="INT",name="Fixture",status="planned"}))).GetProperty("id").GetGuid();
                var gateway=(await Read(await api.PostAsJsonAsync("/api/v1/edge-management",new{siteId=site,code="INT",name="Fixture"}))).GetProperty("id").GetGuid();
                var channel=(await Read(await api.PostAsJsonAsync(Channels,new{assetId=asset,gatewayId=gateway,code="measured",name="Capture",protocol="mqtt",sourceRef="sensor.real",unit="Cel",sourceKind="measured",minIntervalSeconds=5}))).GetProperty("id").GetGuid();
                var ids=Enumerable.Range(0,count).Select(_=>Guid.NewGuid()).ToArray();
                await using var insert=h.Source.CreateCommand("""
                    INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
                    SELECT id,@org,@work,@actor,@asset,@channel,'measured',1,@generated FROM unnest(@ids::uuid[]) id;
                    INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
                    VALUES(gen_random_uuid(),@org,@work,@actor,@asset,@channel,'fixture',1,@generated),
                          (gen_random_uuid(),@org,@work,@actor,@asset,@channel,'measured',1,@generated-interval '8 days');
                    """);
                insert.Parameters.AddWithValue("org",scope.OrganizationId);insert.Parameters.AddWithValue("work",scope.WorkspaceId);
                insert.Parameters.AddWithValue("actor",actor);insert.Parameters.AddWithValue("asset",asset);
                insert.Parameters.AddWithValue("channel",channel);insert.Parameters.AddWithValue("generated",now.AddMinutes(-2));
                insert.Parameters.AddWithValue("ids",ids);
                Assert.Equal(count+2,await insert.ExecuteNonQueryAsync());
                return ids;
            }
            var firstIds=await Seed(h.Scope,h.Client,6);
            var secondIds=await Seed(other,second,6);
            await Seed(unmapped,third,1);

            var firstTenant=Guid.NewGuid();var secondTenant=Guid.NewGuid();
            var options=new CommercialSettings
            {
                Enabled=true,UsageDeliveryEnabled=true,ScheduledUsageDeliveryEnabled=true,
                ScheduledUsageWorkspacesPerCycle=2,ScheduledUsageParallelism=2,
                BaseUrl="https://core.example.invalid",FeatureCode="axonforge.capture",
                UsageMetricCode=metric,UsageStartUtc=now.AddDays(-10),
                Mappings=[
                    new(){OrganizationId=h.Scope.OrganizationId,WorkspaceId=h.Scope.WorkspaceId,TenantId=firstTenant,KeyFile=firstKey},
                    new(){OrganizationId=other.OrganizationId,WorkspaceId=other.WorkspaceId,TenantId=secondTenant,KeyFile=secondKey}
                ]
            };
            options.Validate(false);
            using var handler=new FixtureProvider(firstTenant,secondTenant,firstIds,secondIds);
            using var client=new HttpClient(handler){BaseAddress=new Uri(options.BaseUrl)};
            var clock=new FixedClock(now);
            var delivery=new PostgresCommercialUsageDelivery(h.Source,options,new CorePlatformProductClient(client,options,clock),clock);
            await Task.WhenAll(delivery.SubmitScheduledAsync(h.Scope,default),delivery.SubmitScheduledAsync(other,default),
                delivery.SubmitScheduledAsync(unmapped,default));
            Assert.Equal(5,handler.Events.Count(x=>x.Tenant==firstTenant));
            Assert.Equal(5,handler.Events.Count(x=>x.Tenant==secondTenant));
            var first=await delivery.ReadAsync(h.Scope,default);
            var last=await delivery.ReadAsync(other,default);
            Assert.Equal((6L,0L,1L),(first.Pending,first.Accepted,first.Expired));
            Assert.Equal((1L,5L,1L),(last.Pending,last.Accepted,last.Expired));
            Assert.Equal("unmapped",(await delivery.ReadAsync(unmapped,default)).State);

            // The failed tenant is on its independent retry cooldown. A fresh
            // sixth event and the healthy tenant both continue to progress.
            await Task.WhenAll(delivery.SubmitScheduledAsync(h.Scope,default),delivery.SubmitScheduledAsync(other,default));
            Assert.Equal(6,handler.Events.Count(x=>x.Tenant==firstTenant));
            Assert.Equal(6,handler.Events.Count(x=>x.Tenant==secondTenant));
            Assert.Equal(12,handler.Events.Select(x=>x.Event).Distinct().Count());
            last=await delivery.ReadAsync(other,default);
            Assert.Equal((0L,6L,1L),(last.Pending,last.Accepted,last.Expired));
            await using var audit=h.Source.CreateCommand("""
                SELECT count(*) FROM identity_events
                WHERE actor_id IS NULL AND action IN('commercial.usage-auto-attempted','commercial.usage-auto-accepted')
                  AND (organization_id,workspace_id)=(@org,@work)
                """);
            audit.Parameters.AddWithValue("org",other.OrganizationId);audit.Parameters.AddWithValue("work",other.WorkspaceId);
            Assert.Equal(12L,(long)(await audit.ExecuteScalarAsync())!);
        }
        finally {File.Delete(signing);File.Delete(firstKey);File.Delete(secondKey);}
    }

    private sealed class FixedClock(DateTimeOffset now):TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>now;
    }

    private sealed class FixtureProvider(Guid firstTenant,Guid secondTenant,Guid[] firstIds,Guid[] secondIds):HttpMessageHandler
    {
        public readonly ConcurrentQueue<(Guid Tenant,Guid Event)> Events=new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Post,request.Method);
            Assert.Equal("AXONFORGE",request.Headers.GetValues("X-Product-Code").Single());
            var segments=request.RequestUri.Segments;
            var tenant=Guid.Parse(segments[^2].TrimEnd('/'));
            var payload=await request.Content.ReadFromJsonAsync<JsonElement>(cancellationToken:ct);
            var id=payload.GetProperty("eventId").GetGuid();
            Assert.Equal("axonforge.measured-capture",payload.GetProperty("metricCode").GetString());
            Assert.Equal(1,payload.GetProperty("quantity").GetInt32());
            Assert.Contains(tenant,new[]{firstTenant,secondTenant});
            bool failed=tenant==firstTenant;
            Assert.Equal(failed?"sk_first_fixture_only":"sk_second_fixture_only",request.Headers.GetValues("X-API-Key").Single());
            Assert.Contains(id,failed?firstIds:secondIds);
            Events.Enqueue((tenant,id));
            return failed?new HttpResponseMessage(HttpStatusCode.ServiceUnavailable):
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content=JsonContent.Create(new{tenantId=tenant,productCode="AXONFORGE",eventId=id,accepted=true,duplicate=false})
                };
        }
    }
}
