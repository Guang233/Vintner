namespace Vintner.Core.Launching;

/// <summary>
/// A locale for a Windows game that has none configured, from clear markers in its title or folder
/// (docs/modules/03-prefix.md §7). Without one the game inherits the desktop's locale, and a GBK
/// translation patch under a zh_TW or en_US desktop shows mojibake. Unmarked names give no guess.
/// </summary>
public static class LocaleGuess
{
    private static readonly string[] Simplified = ["汉化", "简体", "简中", "中文版", "CHS", "[CN]"];
    private static readonly string[] Traditional = ["漢化", "繁體", "繁中", "繁体", "CHT", "[TW]"];

    public static string? For(string title, string installDirectory)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(installDirectory);
        var text = title + " " + Path.GetFileName(installDirectory.TrimEnd('/', '\\'));
        if (Traditional.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase)))
        {
            return "zh_TW.UTF-8";
        }

        if (Simplified.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase)))
        {
            return "zh_CN.UTF-8";
        }

        // Hiragana or katakana: Japanese.
        return text.Any(c => c is >= '\u3040' and <= '\u30FF') ? "ja_JP.UTF-8" : null;
    }
}
