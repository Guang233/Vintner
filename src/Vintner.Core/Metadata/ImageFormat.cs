namespace Vintner.Core.Metadata;

/// <summary>
/// Tells an image's format from its first bytes. Artwork URLs often say ".jpg" for WebP or PNG
/// (and some have no extension), so stored files are named after what they contain.
/// </summary>
public static class ImageFormat
{
    /// <summary>Bytes needed by <see cref="ExtensionOf"/>.</summary>
    public const int HeaderLength = 16;

    /// <summary>".jpg", ".png", ".gif", ".webp", ".bmp" or ".avif"; null when not recognized.</summary>
    public static string? ExtensionOf(ReadOnlySpan<byte> header) => header switch
    {
        [0xFF, 0xD8, 0xFF, ..] => ".jpg",
        [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => ".png",
        [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => ".gif",
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => ".webp",
        [(byte)'B', (byte)'M', ..] => ".bmp",
        [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', (byte)'f', ..] => ".avif",
        _ => null,
    };

    /// <summary>The extension for the file's contents, or null when it cannot be read or recognized.</summary>
    public static string? ExtensionOf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[HeaderLength];
            var read = stream.ReadAtLeast(header, HeaderLength, throwOnEndOfStream: false);
            return ExtensionOf(header[..read]);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
