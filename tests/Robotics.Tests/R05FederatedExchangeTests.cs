using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Integrations;
using Xunit;

namespace Robotics.Tests;

public sealed class R05FederatedExchangeTests
{
    [Fact]
    public async Task Introspection_is_live_audience_bound_mapping_bound_and_one_time()
    {
        await using var h=await IdentityHarness.CreateAsync(true);
        var role=(await (await h.Client.PostAsJsonAsync("/api/v1/identity/roles",new CreateRole("Federated reader",[Permissions.RegistryRead])))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        var user=(await (await h.Client.PostAsJsonAsync("/api/v1/identity/users",new CreateUser("federated.reader","Reader",
            IdentityHarness.AdminPassword,role.Id))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        const string subject="human-subject-1";
        const string secret="fixture-long-secret";
        const string audience="axonforge-fixture";
        const string external="fixture-external-access-token";
        var builder=WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
        await using var upstream=builder.Build();
        var ambiguous=false;var active=true;var returnedSubject=subject;var returnedAudience=audience;var expired=false;var available=true;
        upstream.MapPost("/introspect",async (HttpContext ctx)=>
        {
            if(!available)return Results.StatusCode(503);
            var form=await ctx.Request.ReadFormAsync();
            var expected="Basic "+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("fixture-introspector:"+secret));
            if(ctx.Request.Headers.Authorization!=expected||form["token_type_hint"]!="access_token")return Results.Unauthorized();
            if(ambiguous)return Results.Text($$"""
                {"active":false,"active":true,"sub":"{{subject}}","aud":"{{audience}}","iss":"{{upstream.Urls.Single()}}",
                 "client_id":"fixture-login","token_type":"Bearer","scope":"axonforge.session","exp":{{DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()}}}
                ""","application/json");
            return Results.Ok(new{active,sub=returnedSubject,aud=returnedAudience,iss=upstream.Urls.Single(),
                client_id="fixture-login",token_type="Bearer",scope="axonforge.session",
                exp=DateTimeOffset.UtcNow.AddMinutes(expired?-1:10).ToUnixTimeSeconds()});
        });
        await upstream.StartAsync();
        var file=Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file,secret);
            var settings=new FederatedIdentitySettings {Enabled=true,AllowLoopbackFixture=true,IntrospectionUrl=upstream.Urls.Single()+"/introspect",
                Issuer=upstream.Urls.Single(),Audience=audience,LoginClientId="fixture-login",RequiredScope="axonforge.session",
                IntrospectionClientId="fixture-introspector",SecretFile=file,Mappings=[new(){Subject=subject,
                    AccountId=user.Id,OrganizationId=h.Scope.OrganizationId,WorkspaceId=h.Scope.WorkspaceId}]};
            settings.Validate(true);
            using var http=new HttpClient(new SocketsHttpHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(3),MaxResponseContentBufferSize=32768};
            var service=new IntrospectedFederatedIdentity(http,h.Source,settings,TimeProvider.System);
            returnedAudience="other";Assert.Null(await service.ExchangeAsync(external,default));
            returnedAudience=audience;returnedSubject="unmapped";Assert.Null(await service.ExchangeAsync(external,default));
            returnedSubject=subject;active=false;Assert.Null(await service.ExchangeAsync(external,default));
            active=true;expired=true;Assert.Null(await service.ExchangeAsync(external,default));
            expired=false;available=false;Assert.Null(await service.ExchangeAsync(external,default));
            available=true;ambiguous=true;Assert.Null(await service.ExchangeAsync(external,default));
            ambiguous=false;
            var sessions=await Task.WhenAll(service.ExchangeAsync(external,default),service.ExchangeAsync(external,default));
            var session=Assert.Single(sessions,x=>x is not null)!;
            Assert.True(session.ExpiresAt<=DateTimeOffset.UtcNow.AddMinutes(5));
            var principal=await new PostgresLocalIdentity(h.Source,TimeProvider.System).AuthenticateAsync(session.Token);
            Assert.Equal(user.Id,principal!.ActorId);
            Assert.Equal(h.Scope,principal.Scope);
            Assert.Equal(new[]{Permissions.RegistryRead},principal.Permissions);
            Assert.Null(await service.ExchangeAsync(external,default));
            // Even subsequent privilege changes must not elevate a federated session.
            await using var promote=h.Source.CreateCommand("UPDATE identity_accounts SET role_id=@role WHERE id=@id");
            promote.Parameters.AddWithValue("role",h.AdminRoleId);promote.Parameters.AddWithValue("id",user.Id);await promote.ExecuteNonQueryAsync();
            Assert.Null(await new PostgresLocalIdentity(h.Source,TimeProvider.System).AuthenticateAsync(session.Token));
            Assert.Null(await service.ExchangeAsync(external+"2",default));
            Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/federated-exchange",new{accessToken=external})).StatusCode);
        }
        finally { File.Delete(file); }
    }
}
