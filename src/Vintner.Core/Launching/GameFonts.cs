using System.Security.Cryptography;
using System.Text;

namespace Vintner.Core.Launching;

/// <summary>
/// Fonts that come with a game. Chinese translation patches often draw with a font of their own
/// that maps Chinese characters onto Japanese code points, under the name of a common font
/// (Subahibi's patch ships a <c>font.ttf</c> named SimHei) and ask the player to install it:
/// without it the text comes out garbled. Installed in the game's prefix, it is found before the
/// fonts Vintner and Proton put in place of Windows fonts (Wine skips a replacement for a font
/// that exists).
/// </summary>
public static class GameFonts
{
    private static readonly string[] Extensions = [".ttf", ".ttc", ".otf"];

    /// <summary>Folders next to the executable that hold such fonts.</summary>
    private static readonly string[] FontFolders = ["font", "fonts", "字体", "字體", "フォント"];

    /// <summary>Font files in <paramref name="directory"/> and its font folders.</summary>
    public static IReadOnlyList<string> Find(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var found = new List<string>();
        try
        {
            if (!Directory.Exists(directory))
            {
                return [];
            }

            found.AddRange(Fonts(directory));
            foreach (var sub in Directory.EnumerateDirectories(directory)
                         .Where(d => FontFolders.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)))
            {
                found.AddRange(Fonts(sub));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable folder: nothing to install.
        }

        return found;
    }

    private static IEnumerable<string> Fonts(string directory) =>
        Directory.EnumerateFiles(directory)
            .Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// Copies the fonts into <paramref name="fontsDirectory"/> (the prefix's
    /// <c>C:\windows\Fonts</c>, which Wine loads without registering them); returns the names of
    /// those copied now. A font already there is left; another font of the same file name (from
    /// another game in a shared prefix) keeps its place and this one gets its own name.
    /// </summary>
    public static IReadOnlyList<string> Install(IEnumerable<string> fonts, string fontsDirectory)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        Directory.CreateDirectory(fontsDirectory);
        var copied = new List<string>();
        foreach (var font in fonts)
        {
            var source = new FileInfo(font);
            var target = new FileInfo(Path.Combine(fontsDirectory, source.Name));
            if (target.Exists && !Same(source, target))
            {
                target = new FileInfo(Path.Combine(fontsDirectory, OwnName(source)));
            }

            if (target.Exists && Same(source, target))
            {
                continue;
            }

            source.CopyTo(target.FullName, overwrite: true);
            File.SetLastWriteTimeUtc(target.FullName, source.LastWriteTimeUtc);
            copied.Add(target.Name);
        }

        return copied;
    }

    /// <summary>Takes back what <see cref="Install"/> copied; other files of the same name stay.</summary>
    public static void Remove(IEnumerable<string> fonts, string fontsDirectory)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        foreach (var source in fonts.Select(f => new FileInfo(f)))
        {
            foreach (var target in new[] { source.Name, OwnName(source) }.Select(n => new FileInfo(Path.Combine(fontsDirectory, n))))
            {
                if (target.Exists && Same(source, target))
                {
                    target.Delete();
                }
            }
        }
    }

    /// <summary>The name for a font whose own is taken by another game's.</summary>
    private static string OwnName(FileInfo source)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.FullName)))[..8];
        return Path.GetFileNameWithoutExtension(source.Name) + "-" + hash + source.Extension;
    }

    private static bool Same(FileInfo a, FileInfo b) => a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;
}
