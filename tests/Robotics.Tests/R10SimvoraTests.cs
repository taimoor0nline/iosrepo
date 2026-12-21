using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Robotics.Domain.Records;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class R10SimvoraTests
{
    private const string Root="/api/v1/integrations/simvora";
    [Fact]
    public async Task Catalog_is_optional_scoped_versioned_read_only_and_fails_closed()
    {
        const string workspace="studio-fixture";
        const string token="fixture.catalog.bearer-only";
        var acceptedToken=token;
        var tokenFile=Path.GetTempFileName();
        await File.WriteAllTextAsync(tokenFile,token);
        try
        {
            var builder=WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
            await using var provider=builder.Build();
            var entitled=true; var wrongScope=false; var badVersion=false; var reject=false; var redirect=false; var called=0; var redirected=0;
            string search=null;
            provider.MapGet("/api/integration/v1/provider/capabilities",(HttpContext ctx)=>
            {
                called++;
                Assert.Equal("Bearer "+acceptedToken,ctx.Request.Headers.Authorization.ToString());
                Assert.False(ctx.Request.Headers.ContainsKey("Cookie"));
                return Results.Ok(new {schemaVersion=1,workspaceId=wrongScope?"foreign":workspace,catalog=entitled,launch=true,results=false});
            });
            provider.MapGet("/api/integration/v1/provider/catalog",(HttpContext ctx)=>
            {
                called++;
                Assert.Equal("Bearer "+acceptedToken,ctx.Request.Headers.Authorization.ToString());
                if(redirect)return Results.Redirect("/unexpected");
                if(reject)return Results.Unauthorized();
                search=ctx.Request.Query["search"];
                return Results.Ok(new {schemaVersion=badVersion?2:1,workspaceId=wrongScope?"foreign":workspace,mode="standalone",
                    page=int.Parse(ctx.Request.Query["page"]!),pageSize=int.Parse(ctx.Request.Query["size"]!),total=string.IsNullOrEmpty(search)?1:26,
                    items=new[]{new {referenceId="ref-1",kind="science",sourceId="virtual-motor",title="Virtual motor study",
                        description="External simulated study",domainIds=new[]{"engineering"},tags=new[]{"fixture"}}},
                    groups=Array.Empty<object>(),domains=Array.Empty<object>()});
            });
            provider.MapGet("/unexpected",()=>{redirected++;return Results.Ok();});
            await provider.StartAsync();
            var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
            await using var h=await IdentityHarness.CreateScopedAsync(scope,true,
                "--Simvora:Enabled=true","--Simvora:AllowLoopbackFixture=true",
                "--Simvora:BaseUrl="+provider.Urls.Single(),"--Simvora:Mappings:0:OrganizationId="+scope.OrganizationId,
                "--Simvora:Mappings:0:WorkspaceId="+scope.WorkspaceId,
                "--Simvora:Mappings:0:ProviderWorkspaceId="+workspace,"--Simvora:Mappings:0:TokenFile="+tokenFile);
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(Root+"/catalog")).StatusCode);
            Assert.Equal(0,called);
            var caps=await Read(await h.Client.GetAsync(Root+"/capabilities"));
            Assert.Equal("available",caps.GetProperty("state").GetString());
            Assert.Equal("external-simulation",caps.GetProperty("sourceKind").GetString());
            Assert.False(caps.GetProperty("resultExchangeEnabled").GetBoolean());
            Assert.False(caps.GetProperty("launchEnabled").GetBoolean());
            var page=await Read(await h.Client.GetAsync(Root+"/catalog?page=2&pageSize=25&search="+Uri.EscapeDataString("motor & rotor")));
            Assert.Equal("motor & rotor",search);
            Assert.Equal(26,page.GetProperty("totalCount").GetInt64());
            Assert.Equal(2,page.GetProperty("page").GetInt32());
            Assert.Equal(JsonValueKind.Null,page.GetProperty("unfilteredCount").ValueKind);
            var item=page.GetProperty("items")[0];
            Assert.Equal("ref-1",item.GetProperty("id").GetString());
            Assert.Equal("external-simulation",item.GetProperty("sourceKind").GetString());
            Assert.DoesNotContain(token,page.GetRawText());
            var count=called;
            Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.GetAsync(Root+"/catalog?pageSize=100")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.GetAsync(Root+"/catalog?page=10001")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.GetAsync(Root+"/catalog?page=1&page=2")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.GetAsync(Root+"/catalog?workspaceId=foreign")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.GetAsync(Root+"/catalog?sortBy=sourceId")).StatusCode);
            Assert.Equal(HttpStatusCode.MethodNotAllowed,(await h.Client.PostAsJsonAsync(Root+"/catalog",new {})).StatusCode);
            Assert.Equal(count,called);

            entitled=false;
            Assert.Equal("not-entitled",(await Read(await h.Client.GetAsync(Root+"/capabilities"))).GetProperty("state").GetString());
            count=called;
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
            Assert.Equal(count+1,called); // only capabilities, never catalog
            entitled=true;
            // Replace the local token between requests without restarting the API.
            acceptedToken="fixture.catalog.rotated-bearer";
            var rotatedFile=tokenFile+".next";
            try
            {
                await File.WriteAllTextAsync(rotatedFile,acceptedToken);
                File.Move(rotatedFile,tokenFile,true);
                Assert.Equal(HttpStatusCode.OK,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
            }
            finally { File.Delete(rotatedFile); }
            wrongScope=true;
            Assert.Equal(HttpStatusCode.BadGateway,(await h.Client.GetAsync(Root+"/capabilities")).StatusCode);
            Assert.Equal(HttpStatusCode.BadGateway,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
            wrongScope=false;badVersion=true;
            Assert.Equal(HttpStatusCode.BadGateway,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
            badVersion=false;reject=true;
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
            reject=false;redirect=true;
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
            Assert.Equal(0,redirected);
            redirect=false;

            var other=new RecordScope(scope.OrganizationId,Guid.NewGuid());
            await new Robotics.Infrastructure.Identity.PostgresLocalIdentity(h.Source,TimeProvider.System)
                .ProvisionAsync(other,"Organization","Other","outside", "Outside admin", IdentityHarness.AdminPassword);
            using var outside=new HttpClient {BaseAddress=h.Client.BaseAddress};
            var session=await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="outside",password=IdentityHarness.AdminPassword}));
            outside.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",session.GetProperty("token").GetString());
            count=called;
            Assert.Equal("unmapped",(await Read(await outside.GetAsync(Root+"/capabilities"))).GetProperty("state").GetString());
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await outside.GetAsync(Root+"/catalog")).StatusCode);
            Assert.Equal(count,called);
            File.Delete(tokenFile);
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
        }
        finally{File.Delete(tokenFile);}
    }

    [Fact]
    public async Task Standalone_mode_stays_available_with_no_provider_configuration()
    {
        await using var h=await IdentityHarness.CreateAsync();
        Assert.Equal("disabled",(await Read(await h.Client.GetAsync(Root+"/capabilities"))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.GetAsync(Root+"/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await h.Client.GetAsync("/api/v1/assets")).StatusCode);
    }
}
