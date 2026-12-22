using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.Logging;
using Vintner.Core.Platform;
using Vintner.Infrastructure.Net;

namespace Vintner.Services;

/// <summary>
/// Loads images from files or URLs (cached under <c>&lt;cache&gt;/images</c>), decoded to the
/// size they are shown at so large libraries stay light.
/// </summary>
public sealed partial class ImageLoader(VintnerHttp http, IAppPaths paths, ILogger<ImageLoader> logger)
{
    /// <summary>For <see cref="LoadAsync"/>: decode at the picture's own size.</summary>
    public const int FullSize = 0;

    private readonly ConcurrentDictionary<string, WeakReference<Bitmap>> _bitmaps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<string?>> _downloads = new(StringComparer.Ordinal);
    private readonly string _cache = Path.Combine(paths.CacheDirectory, "images");

    /// <param name="source">A local path or an http(s) URL.</param>
    /// <param name="width">Decode width in pixels; <see cref="FullSize"/> keeps the picture's own size.</param>
    public async Task<Bitmap?> LoadAsync(string? source, int width, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(source))
        {
            return null;
        }

        var key = source + "|" + width.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (_bitmaps.TryGetValue(key, out var weak) && weak.TryGetTarget(out var cached))
        {
            return cached;
        }

        var file = File.Exists(source) ? source : await _downloads.GetOrAdd(source, DownloadAsync).ConfigureAwait(false);
        if (file is null)
        {
            _downloads.TryRemove(source, out _);
            return null;
        }

        try
        {
            var bitmap = await Task.Run(
                () =>
                {
                    using var stream = File.OpenRead(file);
                    return width == FullSize ? new Bitmap(stream) : Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
                },
                cancellationToken).ConfigureAwait(false);
            _bitmaps[key] = new WeakReference<Bitmap>(bitmap);
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                       or NotSupportedException or NullReferenceException)
        {
            // Skia fails on some files (truncated downloads, odd formats) with a null reference:
            // the picture is missing, nothing more.
            LogDecodeFailed(ex, source, width);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not decode image {Source} at {Width} px")]
    private partial void LogDecodeFailed(Exception exception, string source, int width);

    private async Task<string?> DownloadAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        var name = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        var path = Path.Combine(_cache, name[..2], name);
        if (File.Exists(path))
        {
            return path;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var bytes = await http.Client.GetByteArrayAsync(uri, timeout.Token).ConfigureAwait(false);
            await File.WriteAllBytesAsync(path, bytes, timeout.Token).ConfigureAwait(false);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
    }
}
