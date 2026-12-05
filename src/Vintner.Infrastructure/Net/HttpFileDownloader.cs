using System.Net;
using System.Net.Http.Headers;
using Vintner.Core.Net;

namespace Vintner.Infrastructure.Net;

/// <summary>Downloads to <c>destination.part</c>, resuming with HTTP ranges, then renames.</summary>
internal sealed class HttpFileDownloader(VintnerHttp http) : IFileDownloader
{
    private const int BufferSize = 1 << 16;
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    public async Task DownloadAsync(
        Uri url, string destination, IProgress<(long Received, long? Total)>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        var part = destination + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var existing = File.Exists(part) ? new FileInfo(part).Length : 0;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existing, null);
        }

        using var response = await http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            // The part file is complete (or the server changed): start over.
            File.Delete(part);
            await DownloadAsync(url, destination, progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        response.EnsureSuccessStatusCode();
        var resumed = existing > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        if (!resumed)
        {
            existing = 0;
        }

        var total = response.Content.Headers.ContentLength is { } length ? length + existing : (long?)null;
        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var target = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
        {
            var buffer = new byte[BufferSize];
            var received = existing;
            var lastReport = 0L;
            while (true)
            {
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                stall.CancelAfter(StallTimeout);
                int read;
                try
                {
                    read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException($"No data received for {StallTimeout.TotalSeconds:0} seconds.");
                }

                if (read == 0)
                {
                    break;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                received += read;
                if (received - lastReport >= 1 << 20)
                {
                    lastReport = received;
                    progress?.Report((received, total));
                }
            }

            progress?.Report((received, total));
        }

        File.Move(part, destination, overwrite: true);
    }

    public Task<string> GetStringAsync(Uri url, CancellationToken cancellationToken = default) =>
        http.Client.GetStringAsync(url, cancellationToken);
}
