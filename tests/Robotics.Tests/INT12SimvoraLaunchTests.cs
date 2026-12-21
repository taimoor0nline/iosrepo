using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Robotics.Domain.Records;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT12SimvoraLaunchTests
{
    [Fact]
    public async Task Launch_uses_verified_actor_and_provider_scope_and_rejects_untrusted_tickets()
    {
        var file=Path.GetTempFileName();
        await File.WriteAllTextAsync(file,"fixture.launch.bearer");
        try
        {
            var builder=WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
            await using var provider=builder.Build();
            var allow=true;
            var foreign=false;
            var calls=0;
            string actualActor=null;
            var reference=Guid.NewGuid();
            provider.MapGet("/api/integration/v1/provider/capabilities",()=>Results.Ok(new {schemaVersion=1,workspaceId="studio",catalog=true,launch=allow,results=false}));
            provider.MapPost("/api/integration/v1/provider/launches", async (HttpContext ctx)=>
            {
                calls++;
                Assert.Equal("Bearer fixture.launch.bearer",ctx.Request.Headers.Authorization.ToString());
                var input=await ctx.Request.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                Assert.Equal(reference.ToString("D"),input.GetProperty("simulatorReferenceId").GetString());
                Assert.Equal("mapped-org",input.GetProperty("externalOrganizationId").GetString());
                Assert.Equal(3,input.EnumerateObject().Count());
                actualActor=input.GetProperty("externalUserId").GetString();
                return Results.Ok(new {launchUrl=(foreign?"https://untrusted.example":provider.Urls.Single())+"/integration/launch?ticket="+new string('a',43),
                    expiresAt=DateTimeOffset.UtcNow.AddMinutes(5),authentication="simvora-local-login-required"});
            });
            await provider.StartAsync();
            var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
            await using var h=await IdentityHarness.CreateScopedAsync(scope,true,
                "--Simvora:Enabled=true","--Simvora:LaunchEnabled=true","--Simvora:AllowLoopbackFixture=true",
                "--Simvora:BaseUrl="+provider.Urls.Single(),"--Simvora:Mappings:0:OrganizationId="+scope.OrganizationId,
                "--Simvora:Mappings:0:WorkspaceId="+scope.WorkspaceId,"--Simvora:Mappings:0:ProviderWorkspaceId=studio",
                "--Simvora:Mappings:0:ExternalOrganizationId=mapped-org","--Simvora:Mappings:0:TokenFile="+file);
            const string root="/api/v1/integrations/simvora/";
            var body=new {simulatorReferenceId=reference};
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.PostAsJsonAsync(root+"launches",body)).StatusCode);
            Assert.True((await Read(await h.Client.GetAsync(root+"capabilities"))).GetProperty("launchEnabled").GetBoolean());
            var response=await h.Client.PostAsJsonAsync(root+"launches",body);
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.True(response.Headers.CacheControl!.NoStore);
            var me=await Read(await h.Client.GetAsync("/api/v1/identity/me"));
            Assert.Equal(me.GetProperty("actorId").GetGuid().ToString("D"),actualActor);
            Assert.EndsWith(new string('a',43),(await Read(response)).GetProperty("launchUrl").GetString());
            foreign=true;
            Assert.Equal(HttpStatusCode.BadGateway,(await h.Client.PostAsJsonAsync(root+"launches",body)).StatusCode);
            foreign=false;allow=false;
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.PostAsJsonAsync(root+"launches",body)).StatusCode);
            Assert.Equal(2,calls);
            Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.PostAsJsonAsync(root+"launches",new {simulatorReferenceId=Guid.Empty})).StatusCode);
        }
        finally { File.Delete(file); }
    }
}
