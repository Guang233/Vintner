using System.Net;
using System.Text.RegularExpressions;

namespace Vintner.Core.Metadata;

/// <summary>Turns provider markup into plain text for display.</summary>
public static partial class MetadataText
{
    /// <summary>VNDB formatting codes (<c>[url=…]x[/url]</c>, <c>[spoiler]</c>, <c>[b]</c>…); spoilers are removed.</summary>
    public static string? FromVndb(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var s = VndbSpoiler().Replace(text, string.Empty);
        s = VndbUrl().Replace(s, "$1");
        s = VndbTag().Replace(s, string.Empty);
        return Tidy(s);
    }

    /// <summary>Store HTML (<c>about_the_game</c>) to plain text.</summary>
    public static string? FromHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var s = LineBreak().Replace(html, "\n");
        s = BlockEnd().Replace(s, "\n");
        s = ListItem().Replace(s, "\n• ");
        s = HtmlTag().Replace(s, string.Empty);
        return Tidy(WebUtility.HtmlDecode(s));
    }

    /// <summary>Normalizes line endings and collapses runs of blank lines.</summary>
    public static string? Tidy(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var s = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        s = TrailingSpaces().Replace(s, "\n");
        s = BlankLines().Replace(s, "\n\n").Trim();
        return s.Length == 0 ? null : s;
    }

    [GeneratedRegex(@"\[spoiler\].*?\[/spoiler\]", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex VndbSpoiler();

    [GeneratedRegex(@"\[url=[^\]]*\](.*?)\[/url\]", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex VndbUrl();

    [GeneratedRegex(@"\[/?(b|i|u|s|quote|raw|code)\]", RegexOptions.IgnoreCase)]
    private static partial Regex VndbTag();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"</(p|div|h\d|ul|ol)>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"<li[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"[ \t]+\n")]
    private static partial Regex TrailingSpaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();
}

/// <summary>Hints that a directory holds a visual novel (docs/modules/06-metadata.md §3).</summary>
public static partial class VisualNovelHints
{
    private static readonly string[] EngineFiles =
    [
        "*.xp3",          // KiriKiri
        "*.rpa",          // Ren'Py archives
        "*.ypf",          // YU-RIS
        "*.pfs",          // Artemis
        "Scene.pck",      // SiglusEngine
        "SiglusEngine*.exe",
        "BGI.exe",        // BGI / Ethornell
        "*.int",          // CatSystem2
        "cs2.exe",
        "*.dat.malie",
        "AdvHD.exe",      // Will Plus
        "BHVC.exe",       // BGI, when a translation renamed the main program
        "*.hcb",          // FVP (Favorite)
        "RealLive.exe",   // RealLive (Key, before SiglusEngine)
        "*.npa",          // Nitroplus
        "*.warc",         // Shiina Rio
        "nscript.dat",    // NScripter
        "*.nsa",
    ];

    public static bool Detect(string installDirectory, string title)
    {
        if (Kana().IsMatch(title))
        {
            return true;
        }

        try
        {
            if (!Directory.Exists(installDirectory))
            {
                return false;
            }

            if (Directory.Exists(Path.Combine(installDirectory, "renpy")) || Directory.Exists(Path.Combine(installDirectory, "game", "tl")))
            {
                return true;
            }

            return EngineFiles.Any(pattern => Directory.EnumerateFiles(installDirectory, pattern, SearchOption.TopDirectoryOnly).Any());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"[぀-ヿ]")]
    private static partial Regex Kana();
}
