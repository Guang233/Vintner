using System.Text;

namespace Vintner.Core.Installation;

/// <summary>A way to decode archive file names, with how plausible it is.</summary>
/// <param name="Name">Web name: <c>utf-8</c>, <c>shift_jis</c>, <c>gbk</c> or <c>big5</c>.</param>
/// <param name="Score">0–1; higher is more plausible. Negative when some names are invalid.</param>
/// <param name="Sample">A few decoded names for the preview.</param>
public sealed record EncodingCandidate(string Name, double Score, IReadOnlyList<string> Sample);

/// <summary>
/// Guesses the code page of zip file names stored without the UTF-8 flag — usually Shift-JIS
/// for Japanese releases or GBK for Chinese ones (docs/modules/04-installation.md §4.1).
/// Scores are based on how many double-byte characters fall into the most common ranges of
/// each code page.
/// </summary>
public static class FileNameEncoding
{
    public const string Utf8 = "utf-8";
    public const string ShiftJis = "shift_jis";
    public const string Gbk = "gbk";
    public const string Big5 = "big5";

    public static readonly string[] Supported = [Utf8, ShiftJis, Gbk, Big5];

    static FileNameEncoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Get(string name) => name switch
    {
        Utf8 => new UTF8Encoding(false, throwOnInvalidBytes: false),
        ShiftJis => Encoding.GetEncoding(932),
        Gbk => Encoding.GetEncoding(936),
        Big5 => Encoding.GetEncoding(950),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    /// <summary>Ranks the supported encodings for raw file names, best first.</summary>
    public static IReadOnlyList<EncodingCandidate> Rank(IReadOnlyList<byte[]> names, int sampleSize = 8)
    {
        ArgumentNullException.ThrowIfNull(names);
        var nonAscii = names.Where(n => n.Any(b => b >= 0x80)).ToList();
        var sample = (nonAscii.Count > 0 ? nonAscii : names).Take(sampleSize).ToList();
        var candidates = new List<EncodingCandidate>();
        foreach (var name in Supported)
        {
            var strict = Strict(name);
            var valid = 0;
            foreach (var raw in nonAscii)
            {
                try
                {
                    strict.GetString(raw);
                    valid++;
                }
                catch (DecoderFallbackException)
                {
                    // Not valid in this code page.
                }
            }

            double score;
            if (nonAscii.Count == 0)
            {
                score = name == Utf8 ? 1 : 0.5;
            }
            else if (valid < nonAscii.Count)
            {
                score = -1 + ((double)valid / nonAscii.Count);
            }
            else
            {
                score = name == Utf8 ? 1 : Commonness(name, nonAscii);
            }

            var encoding = Get(name);
            candidates.Add(new EncodingCandidate(name, score, sample.Select(b => encoding.GetString(b)).ToList()));
        }

        // Ties favour Shift-JIS: most such archives are Japanese galgames.
        return candidates
            .OrderByDescending(c => Math.Round(c.Score, 3))
            .ThenBy(c => Array.IndexOf([Utf8, ShiftJis, Gbk, Big5], c.Name))
            .ToList();
    }

    private static Encoding Strict(string name) => name switch
    {
        Utf8 => new UTF8Encoding(false, throwOnInvalidBytes: true),
        _ => Encoding.GetEncoding(Get(name).CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
    };

    /// <summary>Share of double-byte characters in the code page's common ranges.</summary>
    private static double Commonness(string name, IEnumerable<byte[]> names)
    {
        int total = 0, common = 0;
        foreach (var raw in names)
        {
            for (var i = 0; i < raw.Length; i++)
            {
                var lead = raw[i];
                if (lead < 0x80)
                {
                    continue;
                }

                // Half-width katakana in Shift-JIS are single bytes and rare in file names.
                if (name == ShiftJis && lead is >= 0xA1 and <= 0xDF)
                {
                    total++;
                    continue;
                }

                if (i + 1 >= raw.Length)
                {
                    total++;
                    break;
                }

                var code = (lead << 8) | raw[++i];
                total++;
                if (IsCommon(name, code))
                {
                    common++;
                }
            }
        }

        return total == 0 ? 0 : (double)common / total;
    }

    private static bool IsCommon(string name, int code) => name switch
    {
        // Hiragana, katakana, full-width punctuation/alphanumerics and JIS level-1 kanji.
        ShiftJis => code is >= 0x8140 and <= 0x8396 || code is >= 0x889F and <= 0x9872,

        // GB2312 symbols/full-width and level-1 hanzi.
        Gbk => code is >= 0xA1A1 and <= 0xA3FE || ((code >> 8) is >= 0xB0 and <= 0xD7 && (code & 0xFF) is >= 0xA1 and <= 0xFE),

        // Big5 symbols and frequently used characters.
        Big5 => code is >= 0xA140 and <= 0xA3BF || code is >= 0xA440 and <= 0xC67E,
        _ => false,
    };
}
