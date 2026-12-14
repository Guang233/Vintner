using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vintner.Core.Localization;
using Vintner.Core.Metadata;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Runners;
using Vintner.Core.Settings;

namespace Vintner.Infrastructure.Net;

/// <summary>
/// GitHub releases API with ETag caching (docs/modules/02-runners.md §3.1). A 304 response
/// does not count against the rate limit. The optional token comes from the user's settings.
/// </summary>
internal sealed class GitHubReleaseClient : IReleaseClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private readonly ICredentialStore _credentials;
    private readonly string _cacheDirectory;

    public GitHubReleaseClient(VintnerHttp http, ISettingsService settings, ICredentialStore credentials, IAppPaths paths)
    {
        _credentials = credentials;
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(paths);
        _http = http.Client;
        _settings = settings;
        _cacheDirectory = Path.Combine(paths.CacheDirectory, "github");
    }

    /// <summary>API base address; replaceable in tests.</summary>
    public Uri BaseAddress { get; init; } = new("https://api.github.com/");

    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(string repository, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        Directory.CreateDirectory(_cacheDirectory);
        var cacheFile = Path.Combine(_cacheDirectory, repository.Replace('/', '_') + ".json");
        var cached = await ReadCacheAsync(cacheFile, cancellationToken).ConfigureAwait(false);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseAddress, $"repos/{repository}/releases?per_page=30"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if ((_credentials.GetValue(CredentialNames.GitHubToken) ?? _settings.Current.Network.GitHubToken) is { Length: > 0 } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (cached?.ETag is { } etag)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        }

        HttpResponseMessage response;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (cached is not null && !cancellationToken.IsCancellationRequested
                                   && ex is HttpRequestException or OperationCanceledException)
        {
            // Offline: show what we saw last time.
            return Parse(cached.Body);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
            {
                return Parse(cached.Body);
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                if (cached is not null)
                {
                    return Parse(cached.Body);
                }

                throw new RunnerException(LocalizableText.Of("Runner.Error.RateLimited"));
            }

            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var newEtag = response.Headers.ETag?.ToString();
            await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(new CacheEntry(newEtag, body), JsonOptions), cancellationToken)
                .ConfigureAwait(false);
            return Parse(body);
        }
    }

    internal static IReadOnlyList<ReleaseInfo> Parse(string json)
    {
        var releases = JsonSerializer.Deserialize<List<GitHubRelease>>(json, JsonOptions) ?? [];
        return releases
            .Where(r => !r.Draft && r.TagName is not null)
            .Select(r => new ReleaseInfo
            {
                Tag = r.TagName!,
                Name = r.Name,
                IsPrerelease = r.Prerelease,
                PublishedAt = r.PublishedAt,
                Assets = (r.Assets ?? [])
                    .Where(a => a.Name is not null && a.BrowserDownloadUrl is not null)
                    .Select(a => new ReleaseAsset(a.Name!, a.BrowserDownloadUrl!, a.Size, Sha256Of(a.Digest)))
                    .ToList(),
            })
            .ToList();
    }

    /// <summary>GitHub publishes <c>"digest": "sha256:&lt;hex&gt;"</c> for assets uploaded since mid-2025.</summary>
    private static string? Sha256Of(string? digest) =>
        digest is { Length: 71 } && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest[7..].All(Uri.IsHexDigit)
            ? digest[7..].ToLowerInvariant()
            : null;

    private static async Task<CacheEntry?> ReadCacheAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            await using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<CacheEntry>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    private sealed record CacheEntry(string? ETag, string Body);

    private sealed record GitHubRelease(
        [property: JsonPropertyName("tag_name")] string? TagName,
        string? Name,
        bool Draft,
        bool Prerelease,
        [property: JsonPropertyName("published_at")] DateTimeOffset? PublishedAt,
        List<GitHubAsset>? Assets);

    private sealed record GitHubAsset(
        string? Name,
        long Size,
        [property: JsonPropertyName("browser_download_url")] Uri? BrowserDownloadUrl,
        string? Digest = null);
}

/// <summary>The application's shared <see cref="HttpClient"/>.</summary>
public sealed class VintnerHttp : IDisposable
{
    public VintnerHttp()
    {
        Client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        // A generic client name; never include personal data here.
        Client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Vintner", "0.1"));
    }

    public HttpClient Client { get; }

    public void Dispose() => Client.Dispose();
}
