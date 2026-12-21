using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Robotics.Application.Integrations;

namespace Robotics.Infrastructure.Integrations;

public sealed partial class CorePlatformProductClient
{
    // CorePlatform's ApiResponseFilter wraps UsageController.Ok, unlike the
    // JsonResult returned by the product integration delivery endpoint.
    private sealed record UsageEnvelope(bool Success, ProviderUsageRow[]? Data, JsonElement? Error);
    private const int TokenLimit = 16 * 1024;
    private const int ReportLimit = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions UsageJson = new(CorePlatformJson.Options)
    {
        NumberHandling = JsonNumberHandling.Strict
    };

    internal async Task<(string State, ProviderUsageRow[]? Rows)> ReadUsageAsync(
        CommercialMapping mapping, DateOnly from, DateOnly to, CancellationToken ct)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var token = await ReadTokenAsync(mapping.UsageReadTokenFile!,deadline.Token);
            if (token is null) return ("unavailable",null);
            // The usage API derives its tenant from the authenticated principal and omits
            // tenant IDs from rows. Check for a mis-mounted file before dispatch. Only
            // CorePlatform validates the JWT and grants access to the usage ledger.
            var parts = token.Split('.');
            if (parts.Length != 3 || parts.Any(p => p.Length == 0)) return ("unavailable",null);
            using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]),
                new JsonDocumentOptions { AllowDuplicateProperties=false, MaxDepth=8 });
            var root = claims.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tenant_id",out var tenant)
                || tenant.ValueKind != JsonValueKind.String || !tenant.TryGetGuid(out var id)
                || !root.TryGetProperty("exp",out var expiry) || expiry.ValueKind != JsonValueKind.Number
                || !expiry.TryGetInt64(out var exp) || exp <= clock.GetUtcNow().ToUnixTimeSeconds())
                return ("unavailable",null);
            if (id != mapping.TenantId) return ("scope-mismatch",null);

            var metric = settings.UsageMetricCode!;
            var path = FormattableString.Invariant($"api/v1/usage?metricCode={Uri.EscapeDataString(metric)}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
            using var request = new HttpRequestMessage(HttpMethod.Get,path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",token);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache=true, NoStore=true };
            using var response = await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
            if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentRange is not null ||
                !string.Equals(response.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase))
                return ("unavailable",null);
            if (response.Content.Headers.ContentLength > ReportLimit) return ("limit-exceeded",null);
            await response.Content.LoadIntoBufferAsync(ReportLimit,deadline.Token);
            var result = JsonSerializer.Deserialize<UsageEnvelope>(
                await response.Content.ReadAsByteArrayAsync(deadline.Token),UsageJson);
            if (result is not { Success:true, Error:null, Data:{ } rows }) return ("unavailable",null);
            if (rows.Length > UsageReconciliationRules.MaxRows) return ("limit-exceeded",null);
            if (rows.Any(r => r is null || string.IsNullOrWhiteSpace(r.PublicId) || r.Quantity < 1 ||
                string.IsNullOrWhiteSpace(r.Source) || r.MetricCode != metric || r.PeriodDate < from || r.PeriodDate > to)
                || rows.Select(r => r.PublicId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
                return ("unavailable",null);
            return ("available",rows);
        }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return ("limit-exceeded",null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or
            JsonException or NotSupportedException or FormatException)
        {
            return ("unavailable",null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return ("unavailable",null); }
    }

    private static async Task<string?> ReadTokenAsync(string path,CancellationToken ct)
    {
        await using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,true);
        var buffer = new byte[TokenLimit+1];
        var size = await file.ReadAtLeastAsync(buffer,buffer.Length,false,ct);
        if (size == buffer.Length) return null;
        var token = Encoding.UTF8.GetString(buffer,0,size).TrimEnd('\r','\n');
        return token.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? token : null;
    }
}
