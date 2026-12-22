using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Api;
using Robotics.Application.Identity;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT37DistributedRateLimitTests
{
    [Fact]
    public async Task Concurrent_claims_across_independent_sources_share_one_budget_and_expire()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using (var context = db.Open()) await context.Database.MigrateAsync();
        var connection = new NpgsqlConnectionStringBuilder(db.ConnectionString) { Pooling = true }.ConnectionString;
        await using var a = NpgsqlDataSource.Create(connection);
        await using var b = NpgsqlDataSource.Create(connection);
        var stores = new[] { new PostgresApiRateLimitStore(a), new PostgresApiRateLimitStore(b) };
        var bucket = SHA256.HashData(Encoding.UTF8.GetBytes("fixture-actor-scope"));
        var claims = await Task.WhenAll(Enumerable.Range(0, 32).Select(i =>
            stores[i % 2].TryClaimAsync(ApiRateLane.Read, bucket, 9, default)));
        Assert.Equal(9, claims.Count(claim => claim.Allowed));
        Assert.All(claims.Where(claim => !claim.Allowed), claim => Assert.InRange(claim.RetryAfterSeconds, 1, 60));
        // Distinct lanes and scope fingerprints are independent.
        Assert.True((await stores[0].TryClaimAsync(ApiRateLane.Write, bucket, 1, default)).Allowed);
        Assert.True((await stores[0].TryClaimAsync(ApiRateLane.Read, SHA256.HashData([42]), 1, default)).Allowed);
        await using (var current = a.CreateCommand("SELECT used FROM api_rate_limit_windows WHERE lane=7 AND bucket=@bucket"))
        {
            current.Parameters.AddWithValue("bucket", bucket);
            Assert.Equal(9, await current.ExecuteScalarAsync());
        }

        await using (var expire = a.CreateCommand("UPDATE api_rate_limit_windows SET window_until=statement_timestamp()-interval '1 second'"))
            await expire.ExecuteNonQueryAsync();
        var second = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            stores[i % 2].TryClaimAsync(ApiRateLane.Read, bucket, 3, default)));
        Assert.Equal(3, second.Count(claim => claim.Allowed));

        // Expired-row cleanup keeps recent and active windows, deletes at most
        // one thousand rows at a time, and can be run by any replica.
        await using (var seed = a.CreateCommand("""
            INSERT INTO api_rate_limit_windows (lane,bucket,window_until,used)
            SELECT 1, sha256(convert_to('expired-' || n::text,'UTF8')),
                statement_timestamp()-interval '6 minutes', 1 FROM generate_series(1,1001) n
            """)) await seed.ExecuteNonQueryAsync();
        Assert.Equal(1000, await stores[0].PurgeExpiredAsync(default));
        Assert.Equal(1, await stores[1].PurgeExpiredAsync(default));
        Assert.Equal(0, await stores[0].PurgeExpiredAsync(default));
        await using var count = a.CreateCommand("SELECT count(*) FROM api_rate_limit_windows");
        Assert.Equal(3L, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Two_api_replicas_share_ip_and_verified_actor_budgets_and_reject_spoofed_headers()
    {
        string[] settings = ["--ApiRateLimits:LoginPerMinute=3", "--ApiRateLimits:ReadsPerMinute=1"];
        await using var h = await IdentityHarness.CreateAsync(false, settings);
        await using var second = RoboticsWebApp.Build(["--ConnectionStrings:Registry=" + h.ConnectionString,
            "--environment=Production", "--urls=http://127.0.0.1:0", "--Logging:LogLevel:Default=Warning", ..settings]);
        await second.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(second.Urls.Single()) };
        const string login = "/api/v1/identity/login";
        var request = new { username = "admin", password = IdentityHarness.AdminPassword };
        // Initial harness login used one unit. Both hosts can use the remaining
        // two while untrusted forwarded headers do not create extra IP buckets.
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.1");
        var loggedIn = await client.PostAsJsonAsync(login, request);
        loggedIn.EnsureSuccessStatusCode();
        var issued = await loggedIn.Content.ReadFromJsonAsync<IssuedSession>();
        h.Anonymous.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.2");
        (await h.Anonymous.PostAsJsonAsync(login, request)).EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-Forwarded-For");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.3");
        using var blocked = await client.PostAsJsonAsync(login, request);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.InRange(blocked.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await h.Anonymous.PostAsJsonAsync(login, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await h.Anonymous.PostAsJsonAsync(
            "/api/v1/identity/password/recovery-request", new { username = "nobody" })).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued!.Token);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.GetAsync("/api/v1/identity/me")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/v1/identity/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/identity/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task Unavailable_counter_store_fails_closed_without_blocking_liveness_or_logout()
    {
        await using var h = await IdentityHarness.CreateAsync();
        await using (var rename = h.Source.CreateCommand("ALTER TABLE api_rate_limit_windows RENAME TO unavailable_rate_limit_windows"))
            await rename.ExecuteNonQueryAsync();
        using var denied = await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new { username = "admin", password = IdentityHarness.AdminPassword });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
        Assert.DoesNotContain("api_rate_limit_windows", await denied.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await h.Client.GetAsync("/api/v1/identity/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.PostAsync("/api/v1/identity/logout", null)).StatusCode);
    }

    [Theory]
    [InlineData("--ApiRateLimits:LoginPerMinute=0")]
    [InlineData("--ApiRateLimits:EdgePerMinute=100001")]
    [InlineData("--ApiRateLimits:CommercialSyncPerMinute=-1")]
    public void Invalid_ip_budgets_stop_startup(string setting) =>
        Assert.Throws<InvalidOperationException>(() => RoboticsWebApp.Build([setting]));
}
