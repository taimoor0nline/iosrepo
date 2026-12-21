using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Robotics.Domain.Records;
using Xunit;

namespace Robotics.Tests;

public sealed class INT11SimvoraProtocolTests
{
    [Fact]
    public async Task Ambiguous_grants_invalid_pages_and_untrusted_launch_responses_fail_closed()
    {
        var tokenFile=Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tokenFile,"fixture.catalog.token");
            var builder=WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
            await using var provider=builder.Build();
            const string valid="""{"schemaVersion":1,"workspaceId":"studio","catalog":true,"launch":true,"results":false}""";
            var capability=valid;
            var id=Guid.NewGuid();
            string reference=id.ToString();
            var total=1;
            int catalogCalls=0,launchCalls=0;
            provider.MapGet("/api/integration/v1/provider/capabilities",()=>Results.Text(capability,"application/json"));
            provider.MapGet("/api/integration/v1/provider/catalog",()=>
            {
                catalogCalls++;
                return Results.Ok(new{schemaVersion=1,workspaceId="studio",page=1,pageSize=25,total,
                    items=new[]{new{referenceId=reference,kind="science-study",sourceId="virtual",title="Virtual",
                        description="",domainIds=Array.Empty<string>(),tags=Array.Empty<string>()}}});
            });
            var status=200;
            string delay=null;
            provider.MapPost("/api/integration/v1/provider/launches",(HttpContext ctx)=>
            {
                launchCalls++;
                if(delay is not null) ctx.Response.Headers.RetryAfter=delay;
                if(status!=200)return Results.Text("private provider detail",statusCode:status);
                var ticket=provider.Urls.Single()+"/integration/launch?ticket="+new string('b',43);
                return Results.Text($$"""
                    {"launchUrl":"https://foreign.example","launchUrl":"{{ticket}}",
                     "expiresAt":"{{DateTimeOffset.UtcNow.AddMinutes(1):O}}","authentication":"simvora-local-login-required"}
                    ""","application/json");
            });
            await provider.StartAsync();
            var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
            await using var h=await IdentityHarness.CreateScopedAsync(scope,true,
                "--Simvora:Enabled=true","--Simvora:LaunchEnabled=true","--Simvora:AllowLoopbackFixture=true",
                "--Simvora:BaseUrl="+provider.Urls.Single(),"--Simvora:Mappings:0:OrganizationId="+scope.OrganizationId,
                "--Simvora:Mappings:0:WorkspaceId="+scope.WorkspaceId,"--Simvora:Mappings:0:ProviderWorkspaceId=studio",
                "--Simvora:Mappings:0:ExternalOrganizationId=example-org","--Simvora:Mappings:0:TokenFile="+tokenFile);
            const string root="/api/v1/integrations/simvora/";
            Task<HttpResponseMessage> Launch()=>h.Client.PostAsJsonAsync(root+"launches",new{simulatorReferenceId=id});
            foreach(var input in new[]{
                """{"schemaVersion":1,"workspaceId":"foreign","workspaceId":"studio","catalog":true,"launch":true}""",
                """{"schemaVersion":1,"workspaceId":"studio","catalog":false,"Catalog":true,"launch":true}""",
                """{"schemaVersion":"1","workspaceId":"studio","catalog":true,"launch":true}"""})
            {
                capability=input;
                Assert.Equal(HttpStatusCode.BadGateway,(await h.Client.GetAsync(root+"catalog")).StatusCode);
                Assert.Equal(HttpStatusCode.BadGateway,(await Launch()).StatusCode);
            }
            Assert.Equal(0,catalogCalls);
            Assert.Equal(0,launchCalls);
            capability=valid;
            Assert.Equal(HttpStatusCode.OK,(await h.Client.GetAsync(root+"catalog")).StatusCode);
            total=2;
            Assert.Equal(HttpStatusCode.BadGateway,(await h.Client.GetAsync(root+"catalog")).StatusCode);
            total=1;
            reference="not-a-launch-id";
            Assert.Equal(HttpStatusCode.BadGateway,(await h.Client.GetAsync(root+"catalog")).StatusCode);
            Assert.Equal(HttpStatusCode.BadGateway,(await Launch()).StatusCode);
            status=429;
            using var limited=await Launch();
            Assert.Equal(HttpStatusCode.TooManyRequests,limited.StatusCode);
            Assert.Equal(TimeSpan.FromMinutes(5),limited.Headers.RetryAfter?.Delta);
            Assert.DoesNotContain("private provider detail",await limited.Content.ReadAsStringAsync());
            delay="42";
            Assert.Equal(TimeSpan.FromSeconds(42),(await Launch()).Headers.RetryAfter?.Delta);
            status=403;
            Assert.Equal(HttpStatusCode.Forbidden,(await Launch()).StatusCode);
            Assert.Equal(4,launchCalls);
        }
        finally{File.Delete(tokenFile);}
    }
}
