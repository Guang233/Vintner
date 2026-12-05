using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vintner.Core.Metadata;

/// <summary>
/// Name normalization, similarity and candidate scoring (docs/modules/06-metadata.md §4–5).
/// CJK titles are compared as-is (no romanization) against every title and alias of a candidate.
/// </summary>
public static partial class TitleMatcher
{
    /// <summary>Score at or above which the best candidate may be adopted automatically.</summary>
    public const double AutoAdoptThreshold = 0.90;

    /// <summary>Required lead of the best candidate over the second.</summary>
    public const double AutoAdoptLead = 0.10;

    /// <summary>Below this a candidate is not considered a match at all.</summary>
    public const double PendingThreshold = 0.60;

    private static readonly HashSet<string> NoiseWords = new(StringComparer.Ordinal)
    {
        "setup", "launcher", "x64", "x86", "win64", "win32", "64bit", "32bit", "chs", "cht", "eng", "jpn",
        "汉化版", "漢化版", "中文版", "免安装", "免安裝", "完全版", "steam版", "dl版", "パッケージ版",
        "汉化", "硬盘版", "绿色版", "repack", "portable", "gog",
    };

    /// <summary>Lowercased, width-folded, without bracketed tags, noise words and punctuation.</summary>
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var s = name.Normalize(NormalizationForm.FormKC);
        s = CamelCase().Replace(s, "$1 $2");
        s = Brackets().Replace(s, " ");
        s = s.ToLowerInvariant();

        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            sb.Append(char.IsLetterOrDigit(c) || c == '.' ? c : ' ');
        }

        var tokens = sb.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !NoiseWords.Contains(t) && !Version().IsMatch(t))
            .Select(t => t.Trim('.'))
            .Where(t => t.Length > 0);
        return string.Join(' ', tokens);
    }

    /// <summary>0..1 similarity of two names.</summary>
    public static double Similarity(string? a, string? b)
    {
        var x = Compact(Normalize(a));
        var y = Compact(Normalize(b));
        if (x.Length == 0 || y.Length == 0)
        {
            return 0;
        }

        if (x == y)
        {
            return 1;
        }

        var (shorter, longer) = x.Length <= y.Length ? (x, y) : (y, x);
        // Jaro-Winkler rewards shared prefixes; damp it when the lengths differ a lot
        // ("サクラノ詩" vs "サクラノ詩 Re:Graphic Append Disc").
        var lengthRatio = (double)shorter.Length / longer.Length;
        var score = Math.Max(JaroWinkler(x, y) * Math.Min(1, 0.5 + lengthRatio), BigramDice(x, y));
        if (longer.StartsWith(shorter, StringComparison.Ordinal) && shorter.Length >= 3)
        {
            // "Hollow Knight" vs "Hollow Knight: Silksong": related, but not the same title.
            score = Math.Max(score, 0.75 + (0.1 * shorter.Length / longer.Length));
        }

        return score;
    }

    /// <summary>
    /// True when <paramref name="title"/> is <paramref name="name"/> followed by a subtitle
    /// (<c>サクラノ詩－櫻の森の上を舞う－</c> for <c>サクラノ詩</c>).
    /// </summary>
    public static bool IsMainTitleOf(string name, string title)
    {
        var n = Normalize(name);
        var t = title.Normalize(NormalizationForm.FormKC).Trim();
        if (n.Length < 2)
        {
            return false;
        }

        foreach (var separator in new[] { "-", "~", ":", "―", "—", "−", "–", " -", "(", "「", "『" })
        {
            var index = t.IndexOf(separator, 1, StringComparison.Ordinal);
            if (index > 0 && Normalize(t[..index]) == n)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Scores a candidate against the clues (0..1).</summary>
    public static double Score(MetadataClues clues, MetadataCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(clues);
        ArgumentNullException.ThrowIfNull(candidate);
        var titles = candidate.Titles.Append(candidate.Title).Append(candidate.OriginalTitle ?? string.Empty)
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        double best = 0;
        foreach (var (name, weight) in clues.AlternateNames.Select(n => (n, 0.95)).Prepend((clues.Title, 1.0)))
        {
            foreach (var title in titles)
            {
                var s = Similarity(name, title);
                if (s < 1 && IsMainTitleOf(name, title))
                {
                    s = Math.Max(s, 0.93);
                }

                best = Math.Max(best, s * weight);
            }
        }

        if (clues.IsLikelyVisualNovel && candidate.Provider == MetadataProviderId.Steam)
        {
            best -= 0.03;
        }

        return Math.Clamp(best, 0, 1);
    }

    /// <summary>
    /// The candidate to adopt automatically, or null when the user should decide
    /// (docs/modules/06-metadata.md §5). Providers are tried in <paramref name="providerOrder"/>;
    /// within one provider the best candidate must be exact (and the only exact one) or lead the
    /// second by <see cref="AutoAdoptLead"/>. Matches from different providers support each other.
    /// </summary>
    public static MetadataCandidate? PickAutomatic(IReadOnlyList<MetadataCandidate> scored, IReadOnlyList<MetadataProviderId>? providerOrder = null)
    {
        ArgumentNullException.ThrowIfNull(scored);
        var order = providerOrder ?? scored.Select(c => c.Provider).Distinct().ToList();
        foreach (var provider in order)
        {
            var ordered = scored.Where(c => c.Provider == provider).OrderByDescending(c => c.Confidence).ToList();
            if (ordered.Count == 0)
            {
                continue;
            }

            var best = ordered[0];
            var second = ordered.Count > 1 ? ordered[1].Confidence : 0;
            if (best.Confidence >= 0.99 && second < 0.99)
            {
                return best;
            }

            if (best.Confidence >= AutoAdoptThreshold && best.Confidence - second >= AutoAdoptLead)
            {
                return best;
            }
        }

        return null;
    }

    private static string Compact(string normalized) => normalized.Replace(" ", string.Empty, StringComparison.Ordinal);

    internal static double JaroWinkler(string s, string t)
    {
        if (s == t)
        {
            return 1;
        }

        var range = Math.Max(0, (Math.Max(s.Length, t.Length) / 2) - 1);
        var sMatched = new bool[s.Length];
        var tMatched = new bool[t.Length];
        var matches = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var start = Math.Max(0, i - range);
            var end = Math.Min(t.Length - 1, i + range);
            for (var j = start; j <= end; j++)
            {
                if (!tMatched[j] && s[i] == t[j])
                {
                    sMatched[i] = tMatched[j] = true;
                    matches++;
                    break;
                }
            }
        }

        if (matches == 0)
        {
            return 0;
        }

        var transpositions = 0;
        var k = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (!sMatched[i])
            {
                continue;
            }

            while (!tMatched[k])
            {
                k++;
            }

            if (s[i] != t[k])
            {
                transpositions++;
            }

            k++;
        }

        double m = matches;
        var jaro = ((m / s.Length) + (m / t.Length) + ((m - (transpositions / 2.0)) / m)) / 3;
        var prefix = 0;
        while (prefix < Math.Min(4, Math.Min(s.Length, t.Length)) && s[prefix] == t[prefix])
        {
            prefix++;
        }

        return jaro + (prefix * 0.1 * (1 - jaro));
    }

    internal static double BigramDice(string s, string t)
    {
        if (s.Length < 2 || t.Length < 2)
        {
            return s == t ? 1 : 0;
        }

        var a = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < s.Length - 1; i++)
        {
            var bigram = s.Substring(i, 2);
            a[bigram] = a.GetValueOrDefault(bigram) + 1;
        }

        var overlap = 0;
        for (var i = 0; i < t.Length - 1; i++)
        {
            var bigram = t.Substring(i, 2);
            if (a.TryGetValue(bigram, out var count) && count > 0)
            {
                a[bigram] = count - 1;
                overlap++;
            }
        }

        return 2.0 * overlap / (s.Length - 1 + t.Length - 1);
    }

    /// <summary>First four-digit year in a date string (<c>2017 年 2 月 24 日</c>, <c>24 Feb, 2017</c>).</summary>
    public static int? ParseYear(string? text) =>
        text is not null && Year().Match(text) is { Success: true } m ? int.Parse(m.Value, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"(\p{Ll})(\p{Lu})")]
    private static partial Regex CamelCase();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|【[^】]*】|〔[^〕]*〕")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"^v(er)?\.?\d+(\.\d+)*$|^\d+(\.\d+){1,}$")]
    private static partial Regex Version();

    [GeneratedRegex(@"(19|20)\d{2}")]
    private static partial Regex Year();
}
