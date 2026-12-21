using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Infrastructure.Integrations;

public sealed class SimvoraCatalog(HttpClient client, SimvoraSettings settings) : ISimvoraCatalog
{
    private const string Root = "/api/integration/v1/provider/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 16 };

    public async Task<SimvoraStatus> CapabilitiesAsync(RecordScope scope, CancellationToken ct)
    {
        if (!settings.Enabled) return new("disabled", false);
        var mapping = settings.For(scope);
        if (mapping is null) return new("unmapped", false);
        var token = await ReadTokenAsync(mapping.TokenFile, ct);
        return await CatalogAllowedAsync(mapping, token, ct) ? new("available", true) : new("not-entitled", false);
    }

    public async Task<SimvoraCatalogPage> ReadAsync(RecordScope scope, SimvoraQuery query, CancellationToken ct)
    {
        var mapping = settings.For(scope) ?? throw new SimvoraUnavailableException();
        // A direct client request cannot skip the provider's capability decision.
        // Keep the same mounted token for both calls, even during rotation.
        var token = await ReadTokenAsync(mapping.TokenFile, ct);
        if (!await CatalogAllowedAsync(mapping, token, ct)) throw new SimvoraUnavailableException();
        var path = Root + "catalog?page=" + query.Page + "&size=" + query.PageSize;
        if (!string.IsNullOrEmpty(query.Search)) path += "&search=" + Uri.EscapeDataString(query.Search);
        var result = await GetAsync<Catalog>(token, path, ct);
        Verify(result.SchemaVersion, result.WorkspaceId, mapping);
        if (result.Page != query.Page || result.PageSize != query.PageSize || result.Total is null or < 0 || result.Total > (long)query.PageSize * 10000 ||
            result.Items is null || result.Items.Length > query.PageSize || result.Items.Length > result.Total ||
            result.Items.Any(i => i is null || !Valid(i.ReferenceId, 200) || !Valid(i.Kind, 64) ||
                !Valid(i.SourceId, 200) || !Valid(i.Title, 500) || !Valid(i.Description, 8000, true) ||
                !ValidList(i.DomainIds) || !ValidList(i.Tags)) ||
            result.Items.Select(i => i!.ReferenceId).Distinct(StringComparer.Ordinal).Count() != result.Items.Length)
            throw new SimvoraProtocolException();
        return new(result.Items.Select(i => new SimvoraCatalogItem(i!.ReferenceId!, i.Kind!, i.SourceId!,
            i.Title!, i.Description!, i.DomainIds!, i.Tags!)).ToArray(), query.Page, query.PageSize,
            result.Total.Value, string.IsNullOrEmpty(query.Search) ? result.Total.Value : null);
    }

    private async Task<bool> CatalogAllowedAsync(SimvoraMapping mapping, string token, CancellationToken ct)
    {
        var envelope = await GetAsync<Capability>(token, Root + "capabilities", ct);
        Verify(envelope.SchemaVersion, envelope.WorkspaceId, mapping);
        return envelope.Catalog ?? throw new SimvoraProtocolException();
    }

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

    private async Task<T> GetAsync<T>(string token, string path, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
            if (response.StatusCode != HttpStatusCode.OK) throw new SimvoraUnavailableException();
            var body = await response.Content.ReadAsByteArrayAsync(ct);
            return JsonSerializer.Deserialize<T>(body, Json) ?? throw new SimvoraProtocolException();
        }
        catch (JsonException) { throw new SimvoraProtocolException(); }
        catch (HttpRequestException) { throw new SimvoraUnavailableException(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new SimvoraUnavailableException(); }
    }

    private sealed record Capability(int? SchemaVersion, string? WorkspaceId, bool? Catalog);
    private sealed record Catalog(int? SchemaVersion, string? WorkspaceId, int? Page, int? PageSize,
        long? Total, Item?[]? Items);
    private sealed record Item(string? ReferenceId, string? Kind, string? SourceId, string? Title,
        string? Description, string[]? DomainIds, string[]? Tags);
}
