using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Domain.Records;
using Robotics.Application.Integrations;
using Xunit;

namespace Robotics.Tests;

public sealed class R13CommercialStatusTests
{
    [Fact]
    public async Task Standalone_capture_never_calls_provider_and_opt_in_requires_enabled_integration()
    {
        var status=new StubStatus();
        var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
        var policy=new CommercialCapturePolicy(new(),status,TimeProvider.System);
        Assert.Equal(CaptureEntitlement.Allowed,await policy.CheckAsync(scope,default));
        Assert.Equal(0,status.Calls);
        Assert.Throws<InvalidOperationException>(()=>new CommercialSettings{EnforceSimulationCapture=true}.Validate(false));
        Assert.Throws<InvalidOperationException>(()=>new CommercialSettings{ScheduledUsageDeliveryEnabled=true}.Validate(false));
    }
    private sealed class StubStatus:ICommercialStatus
    {
        public int Calls {get;private set;}
        public Task<CommercialStatus> ReadAsync(RecordScope scope,CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new CommercialStatus("unavailable",null,null,null,null,null));
        }
    }
    [Theory]
    [InlineData("AxonForge")]
    [InlineData("AXONFORGE ")]
    [InlineData("OTHER")]
    [InlineData("")]
    public void Invalid_product_pins_are_rejected_before_dispatch(string value)
    {
        Assert.Throws<InvalidOperationException>(()=>new CommercialSettings{ProductCode=value}.Validate(false));
    }

    [Theory]
    [InlineData("AXONFORGE")]
    [InlineData("axonforge")]
    public async Task Tenant_bound_status_is_read_only_fresh_and_fails_closed_on_provider_error(string product)
    {
        var otherCase=product=="AXONFORGE"?"axonforge":"AXONFORGE";
        var lifecycleProduct=product;
        var entitlementProduct=product;
        const string key="sk_commercial_fixture_not_real";
        const string feature="axonforge.simulation-capture";
        var tenant=Guid.NewGuid();
        var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
        var file=Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file,key);
            var builder=WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
            await using var upstream=builder.Build();
            var ambiguous=false;var enabled=true;var active=true;var wrongTenant=false;var expired=false;var available=true;
            bool Authorized(HttpContext ctx)=>available&&ctx.Request.Headers["X-API-Key"]==key&&ctx.Request.Headers["X-Product-Code"]==product;
            upstream.MapGet("/api/v1/product-integration/tenants/{id:guid}/lifecycle",(Guid id,HttpContext ctx)=>
                !Authorized(ctx)||id!=tenant?Results.Unauthorized():Results.Ok(new
                {
                    tenantId=wrongTenant?Guid.NewGuid():tenant,productCode=lifecycleProduct,status="Active",subscriptionStatus="Active",
                    active,issuedAt=DateTimeOffset.UtcNow,expiresAt=DateTimeOffset.UtcNow.AddMinutes(expired?-1:2),revision="fixture-1"
                }));
            upstream.MapGet("/api/v1/product-integration/entitlements/{id:guid}/{code}",(Guid id,string code,HttpContext ctx)=>
                !Authorized(ctx)||id!=tenant||code!=feature?Results.Unauthorized():
                ambiguous?Results.Text($$"""
                    {"tenantId":"{{id}}","productCode":"{{entitlementProduct}}","featureCode":"{{feature}}",
                     "enabled":false,"enabled":true,"ceiling":20,"expiresAt":"{{DateTimeOffset.UtcNow.AddMinutes(2):O}}"}
                    ""","application/json"):Results.Ok(new
                {
                    tenantId=tenant,productCode=entitlementProduct,featureCode=feature,enabled,ceiling=20,expiresAt=DateTimeOffset.UtcNow.AddMinutes(2)
                }));
            await upstream.StartAsync();
            string[] overrides=product=="axonforge"?["--Commercial:ProductCode=axonforge"]:[];
            await using var h=await IdentityHarness.CreateScopedAsync(scope,true,["--Commercial:Enabled=true",
                "--Commercial:EnforceSimulationCapture=true","--Commercial:BaseUrl="+upstream.Urls.Single(),"--Commercial:AllowLoopbackFixture=true","--Commercial:FeatureCode="+feature,
                "--Commercial:Mappings:0:TenantId="+tenant,"--Commercial:Mappings:0:OrganizationId="+scope.OrganizationId,
                "--Commercial:Mappings:0:WorkspaceId="+scope.WorkspaceId,"--Commercial:Mappings:0:KeyFile="+file,..overrides]);
            const string path="/api/v1/workspace/commercial-status";
            async Task<JsonElement> Status(string expected)
            {
                var data=await h.Client.GetFromJsonAsync<JsonElement>(path);
                Assert.Equal(expected,data.GetProperty("state").GetString());
                Assert.DoesNotContain(key,data.GetRawText());
                return data;
            }
            using var unauthenticated=new HttpClient{BaseAddress=h.Client.BaseAddress};
            Assert.Equal(HttpStatusCode.Unauthorized,(await unauthenticated.GetAsync(path)).StatusCode);
            Assert.Equal(20,(await Status("active")).GetProperty("ceiling").GetInt32());
            var capture="/api/v1/integrations/handoff/assets/"+Guid.NewGuid()+"/capture?channelId="+Guid.NewGuid()+"&observedFrom=2026-12-19T00:00:00Z&observedToExclusive=2026-12-20T00:00:00Z";
            // Valid entitlement passes the commercial gate; unknown asset remains a scoped 404.
            Assert.Equal(HttpStatusCode.NotFound,(await h.Client.GetAsync(capture)).StatusCode);
            lifecycleProduct=otherCase;await Status("unavailable");
            lifecycleProduct=product;entitlementProduct=otherCase;await Status("unavailable");
            entitlementProduct=product;
            ambiguous=true;await Status("unavailable");
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.GetAsync(capture)).StatusCode);
            ambiguous=false;
            enabled=false;await Status("not-entitled");
            Assert.Equal(HttpStatusCode.Forbidden,(await h.Client.GetAsync(capture)).StatusCode);
            active=false;await Status("inactive");
            active=enabled=true;wrongTenant=true;await Status("unavailable");
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.GetAsync(capture)).StatusCode);
            wrongTenant=false;expired=true;await Status("unavailable");
            expired=false;available=false;await Status("unavailable");
            available=true;File.Delete(file);await Status("unavailable");
        }
        finally {File.Delete(file);}
    }
}
