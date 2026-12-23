using System.Text;
using Vintner.Core.Fonts;

namespace Vintner.Core.Prefixes;

/// <summary>Which Windows font names are replaced (docs/modules/03-prefix.md §6.3).</summary>
public enum FontReplacementSet
{
    None,
    Japanese,
    Chinese,
}

/// <summary>
/// A reusable prefix configuration (docs/modules/03-prefix.md §4): the built-in ones, and the
/// user's own (<see cref="PrefixTemplateService"/>). Applying one changes the prefix and its
/// launch settings only, never the game's files.
/// </summary>
/// <param name="Id">Stable id stored on the prefix.</param>
/// <param name="Locale">Locale set on the prefix's launch settings, or null.</param>
/// <param name="Fonts">Fonts to install and replace.</param>
/// <param name="Verbs">winetricks verbs.</param>
/// <param name="Name">The user's name for their own templates; built-in ones are named by the UI.</param>
/// <param name="Environment">Environment variables merged into the prefix's launch settings (DLL overrides go in <c>WINEDLLOVERRIDES</c>).</param>
public sealed record PrefixTemplate(
    string Id,
    string? Locale,
    FontReplacementSet Fonts,
    IReadOnlyList<string> Verbs,
    string? Name = null,
    IReadOnlyDictionary<string, string>? Environment = null)
{
    /// <summary>One of the templates that come with Vintner: they cannot be changed or deleted.</summary>
    public bool IsBuiltIn => BuiltIn.Any(t => t.Id == Id);

    public bool Equals(PrefixTemplate? other) =>
        other is not null && Id == other.Id && Locale == other.Locale && Fonts == other.Fonts && Name == other.Name
        && Verbs.SequenceEqual(other.Verbs)
        && (Environment ?? Empty).Count == (other.Environment ?? Empty).Count
        && (Environment ?? Empty).All(e => (other.Environment ?? Empty).TryGetValue(e.Key, out var v) && v == e.Value);

    public override int GetHashCode() => HashCode.Combine(Id, Locale, Fonts, Name, Verbs.Count, Environment?.Count ?? 0);

    private static readonly Dictionary<string, string> Empty = [];

    public const string DefaultId = "default";
    public const string GalgameJapaneseId = "galgame-ja";
    public const string GalgameChineseId = "galgame-zh";
    public const string LegacyId = "legacy";

    public static IReadOnlyList<PrefixTemplate> BuiltIn { get; } =
    [
        new(DefaultId, null, FontReplacementSet.None, []),
        new(GalgameJapaneseId, "ja_JP.UTF-8", FontReplacementSet.Japanese, []),
        new(GalgameChineseId, "zh_CN.UTF-8", FontReplacementSet.Chinese, []),
        new(LegacyId, null, FontReplacementSet.None, ["d3dx9", "vcrun2008"]),
    ];

    /// <summary>A built-in template; <see cref="PrefixTemplateService.Find"/> also knows the user's.</summary>
    public static PrefixTemplate? Find(string? id) => BuiltIn.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// The Galgame template suggested for a visual novel: Chinese for translated releases
    /// (汉化/漢化 or simplified-only titles), Japanese otherwise.
    /// </summary>
    public static PrefixTemplate SuggestGalgame(string title, string installDirectory, string? executable = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        var text = title + " " + System.IO.Path.GetFileName(installDirectory.TrimEnd('/', '\\'));
        var chinese = Launching.LocaleGuess.For(title, installDirectory, executable)?.StartsWith("zh", StringComparison.Ordinal) == true
                      || text.Contains("汉化", StringComparison.Ordinal) || text.Contains("漢化", StringComparison.Ordinal)
                      || text.Contains("中文", StringComparison.Ordinal) || text.Contains("简体", StringComparison.Ordinal)
                      || (!text.Any(c => c is >= '぀' and <= 'ヿ') && text.Any(c => c is >= '一' and <= '鿿'));
        return Find(chinese ? GalgameChineseId : GalgameJapaneseId)!;
    }
}

/// <summary>Font replacement presets: Windows font names mapped to the user's fonts.</summary>
public static class FontReplacements
{
    public static readonly string[] JapaneseSans =
    [
        "MS Gothic", "ＭＳ ゴシック", "MS PGothic", "ＭＳ Ｐゴシック", "MS UI Gothic",
        "Meiryo", "メイリオ", "Meiryo UI", "Yu Gothic", "游ゴシック", "Yu Gothic UI",
    ];

    public static readonly string[] JapaneseSerif = ["MS Mincho", "ＭＳ 明朝", "MS PMincho", "ＭＳ Ｐ明朝", "Yu Mincho", "游明朝"];

    public static readonly string[] Chinese =
    [
        "SimSun", "宋体", "NSimSun", "新宋体", "SimHei", "黑体", "Microsoft YaHei", "微软雅黑", "Microsoft YaHei UI", "KaiTi", "楷体",
        "MingLiU", "細明體", "PMingLiU", "新細明體", "Microsoft JhengHei", "微軟正黑體",
    ];

    /// <summary>Windows font name → replacement family for a set.</summary>
    public static IReadOnlyDictionary<string, string> Build(FontReplacementSet set, FontChoices choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Map(IEnumerable<string> names, FontChoice? font)
        {
            if (font is null)
            {
                return;
            }

            foreach (var name in names)
            {
                map[name] = font.Family;
            }
        }

        switch (set)
        {
            case FontReplacementSet.Japanese:
                Map(JapaneseSans, choices.JapaneseSans);
                Map(JapaneseSerif, choices.JapaneseSerif ?? choices.JapaneseSans);
                break;
            case FontReplacementSet.Chinese:
                // Translated releases often keep the original Japanese font names.
                var chinese = choices.Chinese ?? choices.JapaneseSans;
                Map(JapaneseSans, chinese);
                Map(JapaneseSerif, chinese);
                Map(Chinese, chinese);
                break;
        }

        return map;
    }

    /// <summary>The font files a set needs.</summary>
    public static IReadOnlyList<FontChoice> Files(FontReplacementSet set, FontChoices choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        FontChoice?[] files = set switch
        {
            FontReplacementSet.Japanese => [choices.JapaneseSans, choices.JapaneseSerif],
            FontReplacementSet.Chinese => [choices.Chinese ?? choices.JapaneseSans],
            _ => [],
        };
        return files.OfType<FontChoice>().DistinctBy(f => f.Path).ToList();
    }
}

/// <summary>Writes <c>.reg</c> files for <c>regedit /S</c> (UTF-16LE, docs/modules/03-prefix.md §8).</summary>
public static class RegFile
{
    public const string FontsKey = @"HKEY_LOCAL_MACHINE\Software\Microsoft\Windows NT\CurrentVersion\Fonts";
    public const string ReplacementsKey = @"HKEY_CURRENT_USER\Software\Wine\Fonts\Replacements";

    /// <summary>Builds the file content; a null value deletes the value.</summary>
    public static string Build(IEnumerable<(string Key, IReadOnlyDictionary<string, string?> Values)> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        var sb = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
        foreach (var (key, values) in sections)
        {
            sb.Append("\r\n[").Append(key).Append("]\r\n");
            foreach (var (name, value) in values.OrderBy(v => v.Key, StringComparer.Ordinal))
            {
                sb.Append('"').Append(Escape(name)).Append("\"=");
                sb.Append(value is null ? "-" : "\"" + Escape(value) + "\"").Append("\r\n");
            }
        }

        return sb.Append("\r\n").ToString();
    }

    public static void Write(string path, string content) =>
        File.WriteAllText(path, content, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));

    internal static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
