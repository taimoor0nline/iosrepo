using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Robotics.Domain.Records;
using Robotics.Application.Integrations;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT02UsageReconciliationTests
{
    private static string Token(Guid tenant,DateTimeOffset expiry)
    {
        var claims=JsonSerializer.SerializeToUtf8Bytes(new{tenant_id=tenant,exp=expiry.ToUnixTimeSeconds()});
        return "fixture."+System.Buffers.Text.Base64Url.EncodeToString(claims)+".fixture";
    }

    [Fact]
    public void Report_distinguishes_conflicts_expiry_and_pending_from_complete_receipts()
    {
        var day=new DateOnly(2026,12,1);
        const string metric="axonforge.capture";
        LocalCaptureReceipt[] local=[
            new(Guid.NewGuid(),day,false,false,false),
            new(Guid.NewGuid(),day,false,true,false),
            new(Guid.NewGuid(),day,true,false,true),
            new(Guid.NewGuid(),day,true,false,false),
            new(Guid.NewGuid(),day,true,false,false)
        ];
        ProviderUsageRow Row(int index)=>new(Guid.NewGuid().ToString(),metric,1,day,"product-app",local[index].EventId.ToString("N"));
        var result=UsageReconciliationRules.Compare(metric,day,day.AddDays(1),local,
            [Row(0),Row(3) with {PeriodDate=day.AddDays(1)},Row(4) with {Source="manual"}]);
        Assert.Equal("discrepancy",result.State);
        Assert.Equal(1,result.Pending);
        Assert.Equal(1,result.Expired);
        Assert.Equal(4,result.Conflicts);
        Assert.Equal(1,result.Missing);
        Assert.Equal(0,result.Matched);
        Assert.Equal(2,result.Accepted);
        Assert.Equal("empty",UsageReconciliationRules.Compare(metric,day,day,[],[]).State);
    }

    [Fact]
    public async Task A_scoped_read_compares_verified_usage_without_submitting_or_settling()
    {
        var tenant=Guid.NewGuid();
        var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
        var tokenFile=Path.GetTempFileName();
        var key=Path.GetTempFileName();
        var signing=Path.GetTempFileName();
        var now=DateTimeOffset.UtcNow;
        var period=DateOnly.FromDateTime(now.UtcDateTime).AddDays(-1);
        var day=period.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        const string metric="axonforge.measured-capture";
        const string route="/api/v1/workspace/usage-reconciliation";
        var url=$"{route}?from={day}&to={day}";
        try
        {
            await File.WriteAllTextAsync(key,"sk_local_fixture_not_a_real_key");
            using(var ec=ECDsa.Create(ECCurve.NamedCurves.nistP256))
                await File.WriteAllTextAsync(signing,ec.ExportPkcs8PrivateKeyPem());
            var token=Token(tenant,now.AddMinutes(30));
            await File.WriteAllTextAsync(tokenFile,token);
            var builder=WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
            await using var upstream=builder.Build();
            var gets=0;
            var eventId=Guid.NewGuid();
            object Row(Guid id,int quantity=1)=>new { publicId=Guid.NewGuid().ToString(),metricCode=metric,
                quantity,periodDate=day,source="product-app",referenceId=id.ToString("N") };
            // MVC wraps UsageController's Ok result, unlike product-integration JsonResults.
            IResult Ledger(params object[] data)=>Results.Ok(new { success=true,data,error=(object)null,traceId="fixture" });
            IResult result=Ledger(Row(eventId));
            upstream.MapGet("/api/v1/usage",(HttpContext context)=>{
                gets++;
                Assert.Equal("Bearer "+token,context.Request.Headers.Authorization.ToString());
                Assert.False(context.Request.Headers.ContainsKey("X-API-Key"));
                Assert.Equal(metric,context.Request.Query["metricCode"].ToString());
                Assert.Equal(day,context.Request.Query["from"].ToString());
                Assert.Equal(day,context.Request.Query["to"].ToString());
                return result;
            });
            await upstream.StartAsync();
            await using var h=await IdentityHarness.CreateScopedAsync(scope,true,
                "--Commercial:Enabled=true","--Commercial:UsageDeliveryEnabled=true",
                "--Commercial:UsageStartUtc="+now.AddDays(-10).ToString("O"),"--Commercial:UsageMetricCode="+metric,
                "--Commercial:BaseUrl="+upstream.Urls.Single(),"--Commercial:AllowLoopbackFixture=true","--Commercial:FeatureCode=axonforge.capture",
                "--Commercial:Mappings:0:TenantId="+tenant,"--Commercial:Mappings:0:OrganizationId="+scope.OrganizationId,
                "--Commercial:Mappings:0:WorkspaceId="+scope.WorkspaceId,"--Commercial:Mappings:0:KeyFile="+key,
                "--Commercial:Mappings:0:UsageReadTokenFile="+tokenFile,
                "--Edge:Enabled=true","--Edge:SigningKeyPath="+signing);
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(url)).StatusCode);
            foreach(var invalid in new[]{route,url+"&from="+day,url+"&tenantId="+tenant,
                route+"?from=2026-02-01&to=2026-01-01",route+"?from=2025-01-01&to=2025-03-01"})
                Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.GetAsync(invalid)).StatusCode);
            Assert.Equal(0,gets);
            var site=(await Read(await h.Client.PostAsJsonAsync("/api/v1/workspace/sites",new{code="INT",name="Integration"}))).GetProperty("id").GetGuid();
            var asset=(await Read(await h.Client.PostAsJsonAsync("/api/v1/assets",new{siteId=site,code="INT",name="Fixture",status="planned"}))).GetProperty("id").GetGuid();
            var gateway=(await Read(await h.Client.PostAsJsonAsync("/api/v1/edge-management",new{siteId=site,code="INT",name="Fixture"}))).GetProperty("id").GetGuid();
            var channel=(await Read(await h.Client.PostAsJsonAsync(Channels,new{assetId=asset,gatewayId=gateway,code="measured",name="Capture",protocol="mqtt",sourceRef="sensor.real",unit="Cel",sourceKind="measured",minIntervalSeconds=5}))).GetProperty("id").GetGuid();
            await using(var cmd=h.Source.CreateCommand("""
                INSERT INTO simulation_capture_usage(id,organization_id,workspace_id,actor_id,asset_id,channel_id,source_kind,samples,generated_at)
                VALUES(@id,@org,@work,@actor,@asset,@channel,'measured',5,@when),
                      (gen_random_uuid(),@org,@work,@actor,@asset,@channel,'fixture',5,@when),
                      (gen_random_uuid(),@org,@work,@actor,@asset,@channel,'measured',5,@when+interval '1 day');
                INSERT INTO capture_usage_delivery(event_id,tenant_id,metric_code,accepted_at) VALUES(@id,@tenant,@metric,now());
                """))
            {
                cmd.Parameters.AddWithValue("id",eventId);cmd.Parameters.AddWithValue("org",scope.OrganizationId);
                cmd.Parameters.AddWithValue("work",scope.WorkspaceId);cmd.Parameters.AddWithValue("actor",h.AdminId);
                cmd.Parameters.AddWithValue("asset",asset);cmd.Parameters.AddWithValue("channel",channel);
                cmd.Parameters.AddWithValue("tenant",tenant);cmd.Parameters.AddWithValue("metric",metric);
                cmd.Parameters.AddWithValue("when",period.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc));
                await cmd.ExecuteNonQueryAsync();
            }
            async Task<JsonElement> Verify(string state)
            {
                var report=await Read(await h.Client.GetAsync(url));
                Assert.Equal(state,report.GetProperty("state").GetString());
                Assert.Equal("not-established",report.GetProperty("invoiceSettlement").GetString());
                Assert.DoesNotContain(token,report.ToString());
                Assert.DoesNotContain(eventId.ToString("N"),report.ToString());
                return report;
            }
            var matched=await Verify("matched");
            foreach(var field in new[]{"matched","expected","accepted","provider"})Assert.Equal(1,matched.GetProperty(field).GetInt32());
            result=Ledger(Row(Guid.NewGuid()));
            var other=await Verify("discrepancy");
            Assert.Equal(1,other.GetProperty("missing").GetInt32());
            Assert.Equal(1,other.GetProperty("unexpected").GetInt32());
            result=Ledger(Row(eventId,2));
            Assert.Equal(1,(await Verify("discrepancy")).GetProperty("conflicts").GetInt32());
            result=Ledger(Row(eventId),Row(eventId));
            Assert.Equal(1,(await Verify("discrepancy")).GetProperty("conflicts").GetInt32());
            result=Results.Ok(new { success=false,data=new[]{Row(eventId)} });
            await Verify("unavailable");
            result=Results.Ok(new { success=true,error=new {code="failed"},data=new[]{Row(eventId)} });
            await Verify("unavailable");
            result=Results.Unauthorized();
            Assert.Equal(JsonValueKind.Null,(await Verify("unavailable")).GetProperty("provider").ValueKind);
            result=Results.Text("""{"success":false,"success":true,"data":[]}""","application/json");
            await Verify("unavailable");
            result=Results.Text(new string(' ',2*1024*1024+1),"application/json");
            await Verify("limit-exceeded");
            var previous=gets;
            await File.WriteAllTextAsync(tokenFile,Token(Guid.NewGuid(),now.AddMinutes(10)));
            await Verify("scope-mismatch");
            await File.WriteAllTextAsync(tokenFile,Token(tenant,now.AddMinutes(-10)));
            await Verify("unavailable");
            Assert.Equal(previous,gets);
            token=Token(tenant,now.AddMinutes(40));
            await File.WriteAllTextAsync(tokenFile,token);
            result=Ledger(Row(eventId));
            await Verify("matched");
            Assert.Equal(previous+1,gets);
        }
        finally {File.Delete(key);File.Delete(tokenFile);File.Delete(signing);}
    }
}
