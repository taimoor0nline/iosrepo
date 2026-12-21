using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Api;
using Robotics.Application.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT22RateLimitTests
{
    [Fact]
    public async Task Fleet_capacity_and_preview_share_the_report_budget_without_blocking_ordinary_reads()
    {
        await using var h = await IdentityHarness.CreateAsync(false, "--ApiRateLimits:ReportsPerMinute=1");
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync("/api/v1/fleet")).StatusCode);
        foreach (var path in new[] { "fleet/", "telemetry-retention/capacity",
                     $"telemetry-retention/{Guid.NewGuid()}/preview" })
            Assert.Equal(HttpStatusCode.TooManyRequests, (await h.Client.GetAsync("/api/v1/" + path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync("/api/v1/identity/me")).StatusCode);
    }

    [Fact]
    public async Task Actor_budgets_span_sessions_keep_operations_separate_and_preserve_logout()
    {
        await using var h = await IdentityHarness.CreateAsync(false,
            "--ApiRateLimits:ReadsPerMinute=1", "--ApiRateLimits:WritesPerMinute=1",
            "--ApiRateLimits:ProviderCallsPerMinute=1", "--ApiRateLimits:ReportsPerMinute=1");
        const string identity = "/api/v1/identity/";
        const string capabilities = "/api/v1/integrations/simvora/capabilities";
        const string reports = "/api/v1/engineering/project/";
        async Task<HttpClient> Login(string username)
        {
            using var response = await h.Anonymous.PostAsJsonAsync(identity + "login",
                new { username, password = IdentityHarness.AdminPassword });
            var session = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>();
            var client = new HttpClient { BaseAddress = h.Client.BaseAddress };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
            return client;
        }
        using var otherSession = await Login("admin");
        using var create = await h.Client.PostAsJsonAsync(identity + "users", new
        {
            username = "rate-reviewer", displayName = "Reviewer", password = IdentityHarness.AdminPassword,
            roleId = h.AdminRoleId
        });
        create.EnsureSuccessStatusCode();
        using var reviewer = await Login("rate-reviewer");
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync(identity + "me")).StatusCode);
        otherSession.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.11");
        using var blocked = await otherSession.GetAsync("/api/v1/assets");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.True(blocked.Headers.CacheControl!.NoStore);
        Assert.Equal(429, (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await reviewer.GetAsync(identity + "me")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await otherSession.PostAsJsonAsync(identity + "roles", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync(capabilities)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await otherSession.GetAsync(capabilities)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync(reports + Guid.NewGuid() + "/pilot-workflow")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await otherSession.GetAsync(reports + Guid.NewGuid() + "/pilot-evidence")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await otherSession.GetAsync(reports + Guid.NewGuid() + "/handover-package")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.PostAsync(identity + "logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Client.GetAsync(identity + "me")).StatusCode);
    }

    [Theory]
    [InlineData("--ApiRateLimits:ReadsPerMinute=0")]
    [InlineData("--ApiRateLimits:ReportsPerMinute=-1")]
    [InlineData("--ApiRateLimits:WritesPerMinute=100001")]
    [InlineData("--ApiRateLimits:ProviderCallsPerMinute=0")]
    public void Invalid_budgets_stop_startup(string setting)
    {
        Assert.Throws<InvalidOperationException>(() => RoboticsWebApp.Build([setting]));
    }
}
