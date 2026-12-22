using System.Text.RegularExpressions;

namespace Vintner.Core.Launching;

/// <summary>
/// A locale for a Windows game that has none configured, from clear markers in its title or folder
/// (docs/modules/03-prefix.md §7). Without one the game inherits the desktop's locale, and a GBK
/// translation patch under a zh_TW or en_US desktop shows mojibake. Unmarked names give no guess.
/// </summary>
public static partial class LocaleGuess
{
    private static readonly string[] Simplified = ["汉化", "简体", "简中", "中文版", "[CN]"];
    private static readonly string[] Traditional = ["漢化", "繁體", "繁中", "繁体", "[TW]"];

    /// <param name="executable">The program that is started: translations often come as their own (<c>BGI_CHS.exe</c>).</param>
    public static string? For(string title, string installDirectory, string? executable = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(installDirectory);
        var text = title + " " + Path.GetFileName(installDirectory.TrimEnd('/', '\\'))
            + " " + Path.GetFileNameWithoutExtension(executable);
        if (Traditional.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase)) || ChtMarker().IsMatch(text))
        {
            return "zh_TW.UTF-8";
        }

        if (Simplified.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase)) || ChsMarker().IsMatch(text))
        {
            return "zh_CN.UTF-8";
        }

        // Hiragana or katakana: Japanese.
        return text.Any(c => c is >= '\u3040' and <= '\u30FF') ? "ja_JP.UTF-8" : null;
    }

    // On its own ("BGI-CHS", "game_chs") or appended with a capital ("SakuraChs", "BankaCHS"), not inside a word ("Fuchs").
    [GeneratedRegex(@"(?<![A-Za-z])(?i:chs)(?![A-Za-z])|(?<=[a-z0-9])(?:CHS|Chs)(?![a-z])")]
    internal static partial Regex ChsMarker();

    [GeneratedRegex(@"(?<![A-Za-z])(?i:cht)(?![A-Za-z])|(?<=[a-z0-9])(?:CHT|Cht)(?![a-z])")]
    internal static partial Regex ChtMarker();
}
