using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;
using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace Robotics.Tests;

public sealed class INT30CommercialSeatTests
{
    private const string Feature = "axonforge.seats";
    private const string Key = "sk_local_seat_fixture_only";
    private const string Product = "AXONFORGE";

    [Fact]
    public void Invalid_or_ambiguous_plans_do_not_silently_enable_unlimited_seats()
    {
        var commercial = new CommercialSettings { Enabled = true, FeatureCode = "axonforge.simulation" };
        var mapping = new SeatMapping { OrganizationId = Guid.NewGuid(), WorkspaceId = Guid.NewGuid(), Limit = 2 };
        Assert.Throws<InvalidOperationException>(() => new SeatSettings { DefaultLimit = 0 }.Validated(commercial));
        Assert.Throws<InvalidOperationException>(() => new SeatSettings { Mappings = [mapping, mapping] }.Validated(commercial));
        Assert.Throws<InvalidOperationException>(() => new SeatSettings { CorePlatformFeature = Feature }.Validated(new()));
        Assert.Throws<InvalidOperationException>(() => new SeatSettings { CorePlatformFeature = commercial.FeatureCode }.Validated(commercial));
        Assert.Throws<InvalidOperationException>(() => new SeatSettings { CorePlatformFeature = "axonforge../test" }.Validated(commercial));
    }

    [Fact]
    public async Task Dedicated_current_seat_entitlement_is_required_on_every_capacity_increase()
    {
        var tenant = Guid.NewGuid();
        var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
        int? ceiling = 2;
        var enabled = true;
        var builder = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0", "--Logging:LogLevel:Default=Warning"]);
        await using var upstream = builder.Build();
        bool Authorized(HttpContext ctx) => ctx.Request.Headers["X-API-Key"] == Key &&
            ctx.Request.Headers["X-Product-Code"] == Product;

        upstream.MapGet($"/api/v1/product-integration/tenants/{tenant}/lifecycle", (HttpContext ctx) =>
            !Authorized(ctx) ? Results.Unauthorized() : Results.Ok(new
            {
                tenantId = tenant, productCode = Product, status = "Active", subscriptionStatus = "Active",
                active = true, issuedAt = DateTimeOffset.UtcNow, expiresAt = DateTimeOffset.UtcNow.AddMinutes(1), revision = "v1"
            }));
        upstream.MapGet($"/api/v1/product-integration/entitlements/{tenant}/{Feature}", (HttpContext ctx) =>
            !Authorized(ctx) ? Results.Unauthorized() : Results.Ok(new
            {
                tenantId = tenant, productCode = Product, featureCode = Feature,
                enabled, ceiling, expiresAt = DateTimeOffset.UtcNow.AddMinutes(1)
            }));
        await upstream.StartAsync();
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, Key);
            await using var h = await IdentityHarness.CreateScopedAsync(scope, true,
                "--Commercial:Enabled=true", "--Commercial:BaseUrl=" + upstream.Urls.Single(),
                "--Commercial:AllowLoopbackFixture=true", "--Commercial:FeatureCode=axonforge.simulation",
                "--Commercial:Mappings:0:TenantId=" + tenant, "--Commercial:Mappings:0:OrganizationId=" + scope.OrganizationId,
                "--Commercial:Mappings:0:WorkspaceId=" + scope.WorkspaceId, "--Commercial:Mappings:0:KeyFile=" + file,
                "--Seats:DefaultLimit=4", "--Seats:CorePlatformFeature=" + Feature);
            const string invitations = "/api/v1/identity/invitations";
            var options = await h.Client.GetFromJsonAsync<InvitationOptions>(invitations + "/options");
            Assert.Equal("coreplatform", options!.Source);
            Assert.Equal(2, options.Limit);
            var issued = await h.Client.PostAsJsonAsync(invitations, new CreateInvitation("new-member", "Member", h.AdminRoleId));
            var invitation = await issued.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedInvitation>();
            var request = new AcceptInvitation(invitation!.Token, "New account fixture password 465");
            ceiling = 1;
            Assert.Equal(HttpStatusCode.Conflict, (await h.Anonymous.PostAsJsonAsync(invitations + "/accept", request)).StatusCode);
            ceiling = null;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await h.Anonymous.PostAsJsonAsync(invitations + "/accept", request)).StatusCode);
            ceiling = 2;
            enabled = false;
            var user = new CreateUser("another", "Another", IdentityHarness.AdminPassword, h.AdminRoleId);
            Assert.Equal(HttpStatusCode.ServiceUnavailable,
                (await h.Client.PostAsJsonAsync("/api/v1/identity/users", user)).StatusCode);
            enabled = true;
            Assert.Equal(HttpStatusCode.NoContent, (await h.Anonymous.PostAsJsonAsync(invitations + "/accept", request)).StatusCode);
            ceiling = 10;
            Assert.Equal(4, (await h.Client.GetFromJsonAsync<InvitationOptions>(invitations + "/options"))!.Limit);
            File.Delete(file);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await h.Client.GetAsync(invitations + "/options")).StatusCode);
        }
        finally { File.Delete(file); }
    }
}
