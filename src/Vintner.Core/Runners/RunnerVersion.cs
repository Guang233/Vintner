using System.Text.RegularExpressions;

namespace Vintner.Core.Runners;

/// <summary>Version ordering and family detection for runner names (docs/modules/02-runners.md §6).</summary>
public static partial class RunnerVersion
{
    /// <summary>Compares names by their numeric segments (<c>GE-Proton9-20</c> &lt; <c>GE-Proton10-3</c>).</summary>
    public static int Compare(string? a, string? b)
    {
        var x = Numbers(a ?? string.Empty);
        var y = Numbers(b ?? string.Empty);
        for (var i = 0; i < Math.Min(x.Count, y.Count); i++)
        {
            var c = x[i].CompareTo(y[i]);
            if (c != 0)
            {
                return c;
            }
        }

        var byCount = x.Count.CompareTo(y.Count);
        return byCount != 0 ? byCount : string.CompareOrdinal(a, b);
    }

    /// <summary>
    /// The major Wine/Proton version in a build name (<c>GE-Proton10-34</c>, <c>proton-cachyos-11.0-…</c>,
    /// <c>wine-10.0</c>): its first number, or null when it has none or it is not a version (a date).
    /// </summary>
    public static int? Major(string? name)
    {
        var numbers = Numbers(name ?? string.Empty);
        return numbers is [var first, ..] && first is > 0 and < 100 ? (int)first : null;
    }

    public static IComparer<string> Comparer { get; } = Comparer<string>.Create(Compare);

    /// <summary>Guesses the family from a directory or display name.</summary>
    public static string DetectFamily(RunnerType type, string name)
    {
        foreach (var (pattern, family) in type == RunnerType.Proton ? ProtonFamilies : WineFamilies)
        {
            if (pattern.IsMatch(name))
            {
                return family;
            }
        }

        return type == RunnerType.Proton ? "Proton" : "Wine";
    }

    // Forks first: Proton-RTSP was published as GE-Proton…-rtsp…, Proton-Wineland as proton-cachyos-wineland-….
    private static readonly (Regex Pattern, string Family)[] ProtonFamilies =
    [
        (Wineland(), "Proton-Wineland"),
        (Rtsp(), "Proton-RTSP"),
        (Anime(), "Proton-Anime"),
        (WeProton(), "WE-Proton"),
        (Hevc(), "Proton-HEVC"),
        (ProtonEm(), "Proton-EM"),
        (GeProton(), "GE-Proton"),
        (CachyOs(), "Proton-CachyOS"),
        (DwProton(), "DW-Proton"),
        (Tkg(), "Proton-tkg"),
        (Valve(), "Valve-Proton"),
    ];

    private static readonly (Regex Pattern, string Family)[] WineFamilies =
    [
        (KronWineProton(), "Wine-Proton"),
        (WineGe(), "Wine-GE"),
        (WineTkg(), "Wine-tkg"),
        (WineStaging(), "Wine-Staging"),
    ];

    private static List<long> Numbers(string s)
    {
        var list = new List<long>();
        foreach (Match m in Digits().Matches(s))
        {
            list.Add(long.TryParse(m.ValueSpan, out var n) ? n : long.MaxValue);
        }

        return list;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"wineland", RegexOptions.IgnoreCase)]
    private static partial Regex Wineland();

    [GeneratedRegex(@"rtsp", RegexOptions.IgnoreCase)]
    private static partial Regex Rtsp();

    [GeneratedRegex(@"anime-proton|proton-anime", RegexOptions.IgnoreCase)]
    private static partial Regex Anime();

    [GeneratedRegex(@"^we-proton", RegexOptions.IgnoreCase)]
    private static partial Regex WeProton();

    [GeneratedRegex(@"proton-hevc", RegexOptions.IgnoreCase)]
    private static partial Regex Hevc();

    [GeneratedRegex(@"^proton-EM-", RegexOptions.IgnoreCase)]
    private static partial Regex ProtonEm();

    [GeneratedRegex(@"^GE-Proton|^Proton-\d+\.\d+-GE|^Proton-GE", RegexOptions.IgnoreCase)]
    private static partial Regex GeProton();

    [GeneratedRegex(@"cachyos", RegexOptions.IgnoreCase)]
    private static partial Regex CachyOs();

    [GeneratedRegex(@"^dw-?proton", RegexOptions.IgnoreCase)]
    private static partial Regex DwProton();

    [GeneratedRegex(@"tkg", RegexOptions.IgnoreCase)]
    private static partial Regex Tkg();

    [GeneratedRegex(@"^Proton( |$|-\d| -)", RegexOptions.IgnoreCase)]
    private static partial Regex Valve();

    [GeneratedRegex(@"^wine-proton", RegexOptions.IgnoreCase)]
    private static partial Regex KronWineProton();

    [GeneratedRegex(@"wine-ge|lutris-ge", RegexOptions.IgnoreCase)]
    private static partial Regex WineGe();

    [GeneratedRegex(@"tkg", RegexOptions.IgnoreCase)]
    private static partial Regex WineTkg();

    [GeneratedRegex(@"staging", RegexOptions.IgnoreCase)]
    private static partial Regex WineStaging();
}
