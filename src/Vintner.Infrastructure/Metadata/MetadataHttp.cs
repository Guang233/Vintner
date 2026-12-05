using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Vintner.Core.Platform;
using Vintner.Infrastructure.Net;

namespace Vintner.Infrastructure.Metadata;

/// <summary>
/// HTTP for metadata providers: per-provider throttling, retry on 429/5xx and an on-disk
/// response cache (docs/modules/06-metadata.md §8).
/// </summary>
internal sealed class MetadataHttp
{
    /// <summary>Identifies the app as required by Bangumi and VNDB; contains no personal data.</summary>
    public const string UserAgent = "Vintner/0.1 (https://github.com/Guang233/Vintner)";

    private readonly HttpClient _http;
    private readonly string _cacheRoot;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Throttle> _throttles = new(StringComparer.Ordinal);

    public MetadataHttp(VintnerHttp http, IAppPaths paths, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(paths);
        _http = http.Client;
        _cacheRoot = Path.Combine(paths.CacheDirectory, "http");
        _time = time;
    }

    public sealed record Request
    {
        public required string Provider { get; init; }

        public HttpMethod Method { get; init; } = HttpMethod.Get;

        public required Uri Url { get; init; }

        public string? JsonBody { get; init; }

        public string? BearerToken { get; init; }

        /// <summary>How long a cached response is reused; zero disables caching.</summary>
        public TimeSpan CacheFor { get; init; } = TimeSpan.FromDays(1);

        /// <summary>Minimum time between two requests to the provider.</summary>
        public TimeSpan MinInterval { get; init; } = TimeSpan.FromMilliseconds(300);
    }

    /// <summary>Returns the response body, or null for 404.</summary>
    public async Task<string?> SendAsync(Request request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var cacheFile = CacheFile(request);
        if (request.CacheFor > TimeSpan.Zero && File.Exists(cacheFile)
            && _time.GetUtcNow() - File.GetLastWriteTimeUtc(cacheFile) < request.CacheFor)
        {
            return await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);
        }

        var throttle = _throttles.GetOrAdd(request.Provider, _ => new Throttle());
        for (var attempt = 0; ; attempt++)
        {
            await throttle.WaitAsync(request.MinInterval, _time, cancellationToken).ConfigureAwait(false);
            using var message = new HttpRequestMessage(request.Method, request.Url);
            message.Headers.UserAgent.ParseAdd(UserAgent);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (request.BearerToken is { Length: > 0 } token)
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            if (request.JsonBody is not null)
            {
                message.Content = new StringContent(request.JsonBody, Encoding.UTF8, "application/json");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await _http.SendAsync(message, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if ((response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500) && attempt < 3)
            {
                var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, attempt + 1));
                await Task.Delay(delay < TimeSpan.FromSeconds(30) ? delay : TimeSpan.FromSeconds(30), _time, cancellationToken).ConfigureAwait(false);
                continue;
            }

            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (request.CacheFor > TimeSpan.Zero)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                await File.WriteAllTextAsync(cacheFile, body, cancellationToken).ConfigureAwait(false);
            }

            return body;
        }
    }

    /// <summary>True when the URL answers a HEAD request with success (artwork probing).</summary>
    public async Task<bool> ExistsAsync(Uri url, CancellationToken cancellationToken)
    {
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Head, url);
            message.Headers.UserAgent.ParseAdd(UserAgent);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await _http.SendAsync(message, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private string CacheFile(Request request)
    {
        var key = $"{request.Method}\n{request.Url}\n{request.JsonBody}\n{(request.BearerToken is null ? 0 : 1)}";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(_cacheRoot, request.Provider, hash + ".json");
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA1001:Types that own disposable fields should be disposable",
        Justification = "Lives as long as the application; SemaphoreSlim without AvailableWaitHandle holds no OS resources.")]
    private sealed class Throttle
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private DateTimeOffset _last;

        public async Task WaitAsync(TimeSpan interval, TimeProvider time, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var wait = _last + interval - time.GetUtcNow();
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, time, cancellationToken).ConfigureAwait(false);
                }

                _last = time.GetUtcNow();
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
