using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Xunit;

namespace Robotics.Tests;

public sealed class R05CorePlatformTests
{
    [Fact]
    public async Task CorePlatform_key_is_live_verified_and_local_binding_cannot_grant_admin_or_cross_scope()
    {
        var builder = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
        await using var upstream = builder.Build();
        var ambiguous = false;
        var active = true;
        var success = true;
        var bare = false;
        var expired = false;
        object error = null;
        var allowScope = true;
        var wrongTenant = false;
        var fixtureKey = "sk_fixture_only_coreplatform_key";
        upstream.MapPost("/api/v1/service-identity/introspect", (HttpContext context) =>
        {
            if (!active || context.Request.Headers["X-API-Key"] != fixtureKey) return Results.Unauthorized();
            if(ambiguous)return Results.Text("""
                {"success":true,"data":{"authenticated":false,"authenticated":true,"tenantPublicId":"tenant-fixture","keyPublicId":"key-fixture",
                 "scopes":["service_identity.introspect","axonforge.registry.read"]},"error":null}
                ""","application/json");
            var data = new { authenticated = true, tenantPublicId = wrongTenant ? "other-tenant" : "tenant-fixture",
                keyPublicId = "key-fixture", scopes = allowScope ? new[] { "service_identity.introspect", "axonforge.registry.read" } : new[] { "service_identity.introspect" },
                expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(expired ? -1 : 5) };
            if (bare) return Results.Ok(data);
            return Results.Ok(new { success, data, error, traceId = context.TraceIdentifier });
        });
        await upstream.StartAsync();
        var scope=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
        await using var h = await IdentityHarness.CreateScopedAsync(scope,true, "--CorePlatform:Enabled=true",
            "--CorePlatform:BaseUrl=" + upstream.Urls.Single(), "--CorePlatform:AllowLoopbackFixture=true",
            "--CorePlatform:Mappings:0:TenantPublicId=tenant-fixture",
            "--CorePlatform:Mappings:0:OrganizationId="+scope.OrganizationId,
            "--CorePlatform:Mappings:0:WorkspaceId="+scope.WorkspaceId);
        var role = await h.Client.PostAsJsonAsync("/api/v1/identity/roles", new CreateRole("API read", [Permissions.RegistryRead]));
        var roleId = (await role.Content.ReadFromJsonAsync<SavedIdentity>())!.Id;
        var service = await h.Client.PostAsJsonAsync("/api/v1/identity/services", new { username = "core-service", displayName = "Core service", roleId });
        service.EnsureSuccessStatusCode();
        var directory = await h.Client.GetFromJsonAsync<JsonElement>("/api/v1/identity/services?search=core-service");
        var serviceId = directory.GetProperty("items")[0].GetProperty("id").GetGuid();

        var binding = await h.Client.PostAsJsonAsync("/api/v1/workspace/core-bindings", new { accountId = serviceId, tenantPublicId = "tenant-fixture", keyPublicId = "key-fixture" });
        Assert.Equal(HttpStatusCode.Created, binding.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await h.Client.PostAsJsonAsync("/api/v1/workspace/core-bindings",new{accountId=serviceId,tenantPublicId="other-tenant",keyPublicId="other-key"})).StatusCode);
        using var external = new HttpClient { BaseAddress = h.Client.BaseAddress };
        external.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("CorePlatform", fixtureKey);
        Assert.Equal(HttpStatusCode.OK, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/identity/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.PostAsJsonAsync("/kinematics/forward", new { })).StatusCode);
        bare = true;
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        bare = false;
        success = false;
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        success = true;
        error = new { code = "denied" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        error = null;
        expired = true;
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        expired = false;
        ambiguous = true;
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        ambiguous = false;
        wrongTenant = true;
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        wrongTenant = false;
        allowScope = false;
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        allowScope = true;
        active = false;
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
        active=true;
        var bound=await binding.Content.ReadFromJsonAsync<SavedIdentity>();
        Assert.Equal(HttpStatusCode.NoContent,(await h.Client.DeleteAsync("/api/v1/workspace/core-bindings/"+bound!.Id+"?version="+bound.Version)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await external.GetAsync("/api/v1/assets/")).StatusCode);
    }
}
