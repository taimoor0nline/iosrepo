using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Robotics.Domain.Records;
using Robotics.Application.Integrations;
using Robotics.Infrastructure.Integrations;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT01CommercialDeliveryTests
{
    [Fact]
    public async Task Directory_and_measured_usage_use_pinned_tenant_bound_contract_and_stable_receipts()
    {
        var tenant=Guid.NewGuid();var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
        var key=Path.GetTempFileName();var signing=Path.GetTempFileName();
        const string metric="axonforge.measured-capture";
        try
        {
            await File.WriteAllTextAsync(key,"sk_int_commercial_fixture_only");
            using(var ec=ECDsa.Create(ECCurve.NamedCurves.nistP256))await File.WriteAllTextAsync(signing,ec.ExportPkcs8PrivateKeyPem());
            var builder=WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
            await using var upstream=builder.Build();
            var ambiguous=false;var wrongTenant=false;var duplicate=false;var fail=false;var calls=0;var received=new List<Guid>();
            var receiptProduct="AXONFORGE";
            bool Authorize(HttpContext ctx,Guid id)=>id==tenant&&ctx.Request.Headers["X-API-Key"]=="sk_int_commercial_fixture_only"&&ctx.Request.Headers["X-Product-Code"]=="AXONFORGE";
            upstream.MapGet("/api/v1/product-integration/identity/{id:guid}/snapshot",(Guid id,HttpContext ctx)=>
                !Authorize(ctx,id)?Results.Unauthorized():Results.Ok(new{tenantId=wrongTenant?Guid.NewGuid():id,provider="coreplatform-saas",
                  revision=new string('a',64),issuedAt=DateTimeOffset.UtcNow,entries=new[]{new{subject=Guid.NewGuid(),displayName="Fixture",active=true}}}));
            upstream.MapPost("/api/v1/product-integration/tenants/{id:guid}/usage",async(Guid id,HttpContext ctx)=>{
                if(!Authorize(ctx,id))return Results.Unauthorized();
                var payload=await ctx.Request.ReadFromJsonAsync<JsonElement>();
                var eventId=payload.GetProperty("eventId").GetGuid();
                Assert.Equal(metric,payload.GetProperty("metricCode").GetString());
                Assert.Equal(1,payload.GetProperty("quantity").GetInt32());
                calls++;received.Add(eventId);
                if(ambiguous)return Results.Text($$"""
                    {"tenantId":"{{id}}","productCode":"AXONFORGE","eventId":"{{eventId}}",
                     "accepted":false,"accepted":true,"duplicate":false}
                    ""","application/json");
                if(fail)return Results.StatusCode(503);
                return Results.Ok(new{tenantId=id,productCode=receiptProduct,eventId,accepted=true,duplicate});
            });
            await upstream.StartAsync();
            await using var h=await IdentityHarness.CreateScopedAsync(scope,true,
                "--Commercial:Enabled=true","--Commercial:DirectoryEnabled=true","--Commercial:UsageDeliveryEnabled=true",
                "--Commercial:UsageStartUtc="+DateTimeOffset.UtcNow.AddDays(-10).ToString("O"),"--Commercial:UsageMetricCode="+metric,
                "--Commercial:BaseUrl="+upstream.Urls.Single(),"--Commercial:AllowLoopbackFixture=true","--Commercial:FeatureCode=axonforge.simulation-capture",
                "--Commercial:Mappings:0:TenantId="+tenant,"--Commercial:Mappings:0:OrganizationId="+scope.OrganizationId,
                "--Commercial:Mappings:0:WorkspaceId="+scope.WorkspaceId,"--Commercial:Mappings:0:KeyFile="+key,
                "--Edge:Enabled=true","--Edge:SigningKeyPath="+signing);
            const string directory="/api/v1/workspace/commercial-directory",delivery="/api/v1/workspace/usage-delivery";
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(directory)).StatusCode);
            Assert.Equal("verified",(await Read(await h.Client.GetAsync(directory))).GetProperty("state").GetString());
            wrongTenant=true;
            Assert.Equal("unavailable",(await Read(await h.Client.GetAsync(directory))).GetProperty("state").GetString());
            var site=(await Read(await h.Client.PostAsJsonAsync("/api/v1/workspace/sites",new{code="INT",name="Integration"}))).GetProperty("id").GetGuid();
            var asset=(await Read(await h.Client.PostAsJsonAsync("/api/v1/assets",new{siteId=site,code="INT",name="Fixture",status="planned"}))).GetProperty("id").GetGuid();
            var gateway=(await Read(await h.Client.PostAsJsonAsync("/api/v1/edge-management",new{siteId=site,code="INT",name="Fixture"}))).GetProperty("id").GetGuid();
            async Task<Guid> Channel(string kind)=> (await Read(await h.Client.PostAsJsonAsync(Channels,new{assetId=asset,gatewayId=gateway,code=kind,name=kind,protocol="mqtt",sourceRef="sensor."+kind,unit="Cel",sourceKind=kind,minIntervalSeconds=5}))).GetProperty("id").GetGuid();
            var measured=await Channel("measured");var fixture=await Channel("fixture");
            var eventId=Guid.NewGuid();
            // SQL seeds immutable test receipts; the capture generation path has its own R13 tests.
            await using(var cmd=h.Source.CreateCommand("""
                INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
                VALUES(@id,@org,@work,@actor,@asset,@channel,'measured',5,now()-interval '1 minute'),
                      (gen_random_uuid(),@org,@work,@actor,@asset,@fixture,'fixture',5,now()-interval '1 minute'),
                      (gen_random_uuid(),@org,@work,@actor,@asset,@channel,'measured',5,now()-interval '8 days')
                """))
            {
                cmd.Parameters.AddWithValue("id",eventId);cmd.Parameters.AddWithValue("org",scope.OrganizationId);
                cmd.Parameters.AddWithValue("work",scope.WorkspaceId);cmd.Parameters.AddWithValue("actor",h.AdminId);
                cmd.Parameters.AddWithValue("asset",asset);cmd.Parameters.AddWithValue("channel",measured);cmd.Parameters.AddWithValue("fixture",fixture);
                await cmd.ExecuteNonQueryAsync();
            }
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.PostAsync(delivery,null)).StatusCode);
            var initial=await Read(await h.Client.GetAsync(delivery));
            Assert.Equal(1,initial.GetProperty("pending").GetInt64());
            Assert.Equal(1,initial.GetProperty("expired").GetInt64());
            fail=true;
            var pending=await Read(await h.Client.PostAsync(delivery,null));
            Assert.Equal(1,pending.GetProperty("pending").GetInt64());
            Assert.Equal(1,calls);
            await Read(await h.Client.PostAsync(delivery,null));Assert.Equal(1,calls);
            await using(var cmd=h.Source.CreateCommand("UPDATE capture_usage_delivery SET last_attempt_at=now()-interval '31 seconds'"))await cmd.ExecuteNonQueryAsync();
            fail=false;duplicate=true;
            var accepted=await Read(await h.Client.PostAsync(delivery,null));
            Assert.Equal(0,accepted.GetProperty("pending").GetInt64());
            Assert.Equal(1,accepted.GetProperty("accepted").GetInt64());
            Assert.Equal(new[]{eventId,eventId},received);
            await Read(await h.Client.PostAsync(delivery,null));Assert.Equal(2,calls);
            // Automatic delivery shares the exact receipt reservation/claim path,
            // remains opt-in, and records service events without a human actor.
            var scheduledId=Guid.NewGuid();
            await using(var cmd=h.Source.CreateCommand("""
                INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
                VALUES(@id,@org,@work,@actor,@asset,@channel,'measured',5,now()-interval '1 minute')
                """))
            {
                cmd.Parameters.AddWithValue("id",scheduledId);cmd.Parameters.AddWithValue("org",scope.OrganizationId);
                cmd.Parameters.AddWithValue("work",scope.WorkspaceId);cmd.Parameters.AddWithValue("actor",h.AdminId);
                cmd.Parameters.AddWithValue("asset",asset);cmd.Parameters.AddWithValue("channel",measured);
                await cmd.ExecuteNonQueryAsync();
            }
            using var client=new HttpClient{BaseAddress=new Uri(upstream.Urls.Single())};
            CommercialSettings SchedulerSettings(bool enabled)=>new(){
                Enabled=true,UsageDeliveryEnabled=true,ScheduledUsageDeliveryEnabled=enabled,
                BaseUrl=upstream.Urls.Single(),AllowLoopbackFixture=true,FeatureCode="axonforge.simulation-capture",
                UsageMetricCode=metric,UsageStartUtc=DateTimeOffset.UtcNow.AddDays(-10),
                Mappings=[new(){TenantId=tenant,OrganizationId=scope.OrganizationId,WorkspaceId=scope.WorkspaceId,KeyFile=key}]
            };
            PostgresCommercialUsageDelivery Scheduled(bool enabled)
            {
                var options=SchedulerSettings(enabled);options.Validate(true);
                return new(h.Source,options,new CorePlatformProductClient(client,options,TimeProvider.System),TimeProvider.System);
            }
            await Scheduled(false).SubmitScheduledAsync(scope,default);
            await Scheduled(true).SubmitScheduledAsync(new RecordScope(Guid.NewGuid(),Guid.NewGuid()),default);
            Assert.Equal(2,calls);
            var scheduler=Scheduled(true);
            await Task.WhenAll(scheduler.SubmitScheduledAsync(scope,default),scheduler.SubmitScheduledAsync(scope,default));
            Assert.Equal(3,calls);
            Assert.Equal(scheduledId,received.Last());
            await Scheduled(true).SubmitScheduledAsync(scope,default);
            Assert.Equal(3,calls);
            var final=await Read(await h.Client.GetAsync(delivery));
            Assert.Equal(2,final.GetProperty("accepted").GetInt64());
            Assert.Equal(0,final.GetProperty("pending").GetInt64());
            await using(var cmd=h.Source.CreateCommand("""
                SELECT count(*) FROM identity_events WHERE target_id=@id AND actor_id IS NULL
                  AND action IN('commercial.usage-auto-attempted','commercial.usage-auto-accepted')
                """))
            {
                cmd.Parameters.AddWithValue("id",scheduledId);
                Assert.Equal(2L,(long)(await cmd.ExecuteScalarAsync())!);
            }
            // Five failing older receipts cannot monopolize every retry cycle.
            await using(var cmd=h.Source.CreateCommand("""
                INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
                SELECT gen_random_uuid(),organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,
                       now() - n*interval '1 minute'
                  FROM simulation_capture_usage CROSS JOIN generate_series(1,6) n WHERE id=@id
                """))
            {
                cmd.Parameters.AddWithValue("id",scheduledId);
                Assert.Equal(6,await cmd.ExecuteNonQueryAsync());
            }
            fail=true;duplicate=false;
            await scheduler.SubmitScheduledAsync(scope,default);
            var firstFailures=received.TakeLast(5).ToHashSet();
            Assert.Equal(5,firstFailures.Count);
            await using(var due=h.Source.CreateCommand("UPDATE capture_usage_delivery SET last_attempt_at=now()-interval '31 seconds' WHERE accepted_at IS NULL"))
                Assert.Equal(5,await due.ExecuteNonQueryAsync());
            ambiguous=true;fail=false;
            await scheduler.SubmitScheduledAsync(scope,default);
            Assert.Single(received.TakeLast(5),id=>!firstFailures.Contains(id));
            Assert.Equal(6,(await scheduler.ReadAsync(scope,default)).Pending);
            ambiguous=false;
            var options=SchedulerSettings(true);
            var productClient=new CorePlatformProductClient(client,options,TimeProvider.System);
            receiptProduct="axonforge";
            Assert.False(await productClient.SubmitAsync(options.Mappings.Single(),Guid.NewGuid(),metric,DateTimeOffset.UtcNow,default));
            receiptProduct="AXONFORGE";
            await scheduler.SubmitScheduledAsync(scope,default);
            Assert.Equal(5,(await scheduler.ReadAsync(scope,default)).Pending);
            await using(var cmd=h.Source.CreateCommand("UPDATE capture_usage_delivery SET metric_code='axonforge.other'"))
                await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>cmd.ExecuteNonQueryAsync());
        }
        finally{File.Delete(key);File.Delete(signing);}
    }
}
