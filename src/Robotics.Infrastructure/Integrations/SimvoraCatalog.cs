using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Robotics.Application.Assets;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Integrations;

public sealed class SimvoraCatalog(HttpClient client, SimvoraSettings settings) : ISimvoraCatalog
{
    private const string Root = "/api/integration/v1/provider/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16,
        AllowDuplicateProperties = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict
    };

    public async Task<SimvoraStatus> CapabilitiesAsync(RecordScope scope, CancellationToken ct)
    {
        if (!settings.Enabled) return new("disabled", false);
        var mapping = settings.For(scope);
        if (mapping is null) return new("unmapped", false);
        var token = await ReadTokenAsync(mapping.TokenFile, ct);
        var capability = await CapabilitiesForAsync(mapping, token, ct);
        return capability.Catalog == true ? new("available", true, settings.LaunchEnabled && capability.Launch == true,
            settings.ResultsEnabled && capability.Results == true) : new("not-entitled", false);
    }

    public async Task<SimvoraCatalogPage> ReadAsync(RecordScope scope, SimvoraQuery query, CancellationToken ct)
    {
        var mapping = settings.For(scope) ?? throw new SimvoraUnavailableException();
        // A direct client request cannot skip the provider's capability decision.
        // Keep the same mounted token for both calls, even during rotation.
        var token = await ReadTokenAsync(mapping.TokenFile, ct);
        var capability = await CapabilitiesForAsync(mapping, token, ct);
        if (capability.Catalog != true) throw new SimvoraUnavailableException();
        var launchable = settings.LaunchEnabled && capability.Launch == true;
        var path = Root + "catalog?page=" + query.Page + "&size=" + query.PageSize;
        if (!string.IsNullOrEmpty(query.Search)) path += "&search=" + Uri.EscapeDataString(query.Search);
        var result = await GetAsync<Catalog>(token, path, ct);
        Verify(result.SchemaVersion, result.WorkspaceId, mapping);
        var offset = (long)(query.Page - 1) * query.PageSize;
        if (result.Page != query.Page || result.PageSize != query.PageSize || result.Total is null or < 0 || result.Total > (long)query.PageSize * 10000 ||
            result.Items is null || result.Items.Length != Math.Clamp(result.Total.Value - offset, 0L, query.PageSize) ||
            result.Items.Any(i => i is null || !ValidReference(i.ReferenceId, launchable) || !Valid(i.Kind, 64) ||
                !Valid(i.SourceId, 200) || !Valid(i.Title, 500) || !Valid(i.Description, 8000, true) ||
                !ValidList(i.DomainIds) || !ValidList(i.Tags)) ||
            result.Items.Select(i => i!.ReferenceId).Distinct(launchable ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).Count() != result.Items.Length)
            throw new SimvoraProtocolException();
        return new(result.Items.Select(i => new SimvoraCatalogItem(i!.ReferenceId!, i.Kind!, i.SourceId!,
            i.Title!, i.Description!, i.DomainIds!, i.Tags!)).ToArray(), query.Page, query.PageSize,
            result.Total.Value, string.IsNullOrEmpty(query.Search) ? result.Total.Value : null);
    }

    public async Task<ValidatedResultManifest> ResultAsync(RecordScope scope, Guid actorId, SimvoraResultImport request, CancellationToken ct)
    {
        request.Validate();
        if (actorId == Guid.Empty) throw new ArgumentException();
        var mapping = settings.For(scope) ?? throw new SimvoraUnavailableException();
        if (!settings.ResultsEnabled || mapping.ExternalOrganizationId is null) throw new SimvoraUnavailableException();
        var token = await ReadTokenAsync(mapping.TokenFile, ct);
        var capability = await CapabilitiesForAsync(mapping, token, ct);
        if (capability.Catalog != true || capability.Results != true) throw new SimvoraUnavailableException();

        // The local project never leaves AxonForge. The scoped token and verified user
        // identify a single release authorized by Studio for the linked actor.
        var payload = JsonSerializer.Serialize(new
        {
            schemaVersion = 1, workspaceId = mapping.ProviderWorkspaceId,
            externalOrganizationId = mapping.ExternalOrganizationId, externalUserId = actorId.ToString("D"),
            runId = request.RunId
        }, Json);
        var body = await ReceiveAsync(token, Root + "results", HttpMethod.Post, payload, ct);
        return SimvoraResultRules.Bind(request, mapping, actorId, body, DateTimeOffset.UtcNow);
    }

    public async Task<SimvoraLaunch> LaunchAsync(RecordScope scope, Guid actorId, Guid simulatorReferenceId, CancellationToken ct)
    {
        if (actorId == Guid.Empty || simulatorReferenceId == Guid.Empty) throw new ArgumentException();
        var mapping = settings.For(scope) ?? throw new SimvoraUnavailableException();
        if (!settings.LaunchEnabled || mapping.ExternalOrganizationId is null) throw new SimvoraUnavailableException();
        var token = await ReadTokenAsync(mapping.TokenFile, ct);
        var capability = await CapabilitiesForAsync(mapping, token, ct);
        if (capability.Catalog != true || capability.Launch != true) throw new SimvoraUnavailableException();
        // The mapped local actor must already be linked in Studio. Never accept another identity from the caller.
        var payload = JsonSerializer.Serialize(new
        {
            simulatorReferenceId = simulatorReferenceId.ToString("D"),
            externalOrganizationId = mapping.ExternalOrganizationId,
            externalUserId = actorId.ToString("D")
        }, Json);
        var result = await SendAsync<LaunchResponse>(token, Root + "launches", HttpMethod.Post, payload, ct);
        var origin = client.BaseAddress!;
        var now = DateTimeOffset.UtcNow;
        if (!Uri.TryCreate(result.LaunchUrl, UriKind.Absolute, out var uri) ||
            uri.GetLeftPart(UriPartial.Authority) != origin.GetLeftPart(UriPartial.Authority) ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/integration/launch" ||
            !System.Text.RegularExpressions.Regex.IsMatch(uri.Query, @"^\?ticket=[A-Za-z0-9_-]{43}$") ||
            result.Authentication != "simvora-local-login-required" ||
            result.ExpiresAt is null || result.ExpiresAt <= now || result.ExpiresAt > now.AddMinutes(5).AddSeconds(15))
            throw new SimvoraProtocolException();
        return new(uri.AbsoluteUri, result.ExpiresAt.Value);
    }

    private async Task<Capability> CapabilitiesForAsync(SimvoraMapping mapping, string token, CancellationToken ct)
    {
        var envelope = await GetAsync<Capability>(token, Root + "capabilities", ct);
        Verify(envelope.SchemaVersion, envelope.WorkspaceId, mapping);
        if (envelope.Catalog is null) throw new SimvoraProtocolException();
        return envelope;
    }

    private static bool ValidReference(string? value, bool launchable) => launchable
        ? value is { Length: 36 } && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty
        : Valid(value, 200);

    private static bool Valid(string? value, int max, bool allowEmpty = false) =>
        value is not null && value.Length <= max && (allowEmpty || !string.IsNullOrWhiteSpace(value)) &&
        !value.Any(c => char.IsControl(c) && !(allowEmpty && c is '\r' or '\n' or '\t'));
    private static bool ValidList(string[]? values) => values is {Length: <=64} && values.All(v => Valid(v, 200));
    private static void Verify(int? version, string? workspace, SimvoraMapping mapping)
    {
        if (version != 1 || !string.Equals(workspace, mapping.ProviderWorkspaceId, StringComparison.Ordinal))
            throw new SimvoraProtocolException();
    }

    private static async Task<string> ReadTokenAsync(string path, CancellationToken ct)
    {
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
            var bytes = new byte[8193];
            int length = 0;
            while (length < bytes.Length)
            {
                var read = await file.ReadAsync(bytes.AsMemory(length), ct);
                if (read == 0) break;
                length += read;
            }
            if (length == bytes.Length) throw new SimvoraUnavailableException();
            var token = Encoding.UTF8.GetString(bytes, 0, length).Trim();
            if (token.Length < 16 || !token.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                throw new SimvoraUnavailableException();
            return token;
        }
        catch (IOException) { throw new SimvoraUnavailableException(); }
        catch (UnauthorizedAccessException) { throw new SimvoraUnavailableException(); }
    }

    private Task<T> GetAsync<T>(string token, string path, CancellationToken ct) =>
        SendAsync<T>(token, path, HttpMethod.Get, null, ct);

    private async Task<T> SendAsync<T>(string token, string path, HttpMethod method, string? payload, CancellationToken ct)
    {
        var body = await ReceiveAsync(token, path, method, payload, ct);
        try { return JsonSerializer.Deserialize<T>(body, Json) ?? throw new SimvoraProtocolException(); }
        catch (JsonException) { throw new SimvoraProtocolException(); }
    }

    private async Task<byte[]> ReceiveAsync(string token, string path, HttpMethod method, string? payload, CancellationToken ct)
    {
        var result = path == Root + "results";
        try
        {
            using var request = new HttpRequestMessage(method, path);
            if (payload is not null) request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                // Studio limits outstanding one-time launch tickets for their five-minute lifetime.
                // Never replay a launch or pass an arbitrary provider header to the browser.
                var retry = response.Headers.RetryAfter;
                var seconds = (retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow))?.TotalSeconds;
                var wait = seconds is > 0 and <= 999999 ? (int)Math.Ceiling(seconds.Value) :
                    path == Root + "launches" ? 300 : 60;
                throw new SimvoraThrottledException(wait);
            }
            if (result && response.StatusCode == HttpStatusCode.NotFound) throw new KeyNotFoundException();
            if (result && response.StatusCode == HttpStatusCode.Forbidden) throw new SimvoraResultDeniedException();
            if (method == HttpMethod.Post && response.StatusCode == HttpStatusCode.Forbidden)
                throw new SimvoraLaunchDeniedException();
            if (response.StatusCode != HttpStatusCode.OK) throw new SimvoraUnavailableException();
            if (result && !string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json",
                    StringComparison.OrdinalIgnoreCase)) throw new SimvoraProtocolException();
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (HttpRequestException) { throw new SimvoraUnavailableException(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new SimvoraUnavailableException(); }
    }

    private sealed record Capability(int? SchemaVersion, string? WorkspaceId, bool? Catalog, bool? Launch, bool? Results);
    private sealed record LaunchResponse(string? LaunchUrl, DateTimeOffset? ExpiresAt, string? Authentication);
    private sealed record Catalog(int? SchemaVersion, string? WorkspaceId, int? Page, int? PageSize,
        long? Total, Item?[]? Items);
    private sealed record Item(string? ReferenceId, string? Kind, string? SourceId, string? Title,
        string? Description, string[]? DomainIds, string[]? Tags);
}
