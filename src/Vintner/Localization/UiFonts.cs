using Avalonia.Media;

namespace Vintner.Localization;

/// <summary>
/// Font fallback chains (docs/modules/09-i18n.md §4). Inter has no CJK glyphs, and
/// the same Han character has different glyph shapes in Simplified Chinese,
/// Traditional Chinese and Japanese, so the CJK fallback order follows the UI language.
/// Fonts that are not installed are skipped by the font manager.
/// </summary>
public static class UiFonts
{
    /// <summary>The UI font, bundled by Avalonia.Fonts.Inter (also used in Themes/Typography.axaml).</summary>
    public const string Inter = "avares://Avalonia.Fonts.Inter/Assets#Inter";

    public static FontFamily InterFamily { get; } = new(Inter);

    private static readonly string[] SimplifiedChinese =
        ["Noto Sans CJK SC", "Source Han Sans SC", "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "WenQuanYi Micro Hei"];

    private static readonly string[] TraditionalChinese =
        ["Noto Sans CJK TC", "Source Han Sans TC", "Microsoft JhengHei UI", "Microsoft JhengHei", "PingFang TC"];

    private static readonly string[] Japanese =
        ["Noto Sans CJK JP", "Source Han Sans JP", "Yu Gothic UI", "Meiryo UI", "Meiryo", "Hiragino Sans"];

    private static readonly string[] Korean =
        ["Noto Sans CJK KR", "Source Han Sans KR", "Malgun Gothic"];

    public static IReadOnlyList<string> CjkFallbackOrder(string cultureName)
    {
        IEnumerable<string[]> groups = cultureName switch
        {
            _ when cultureName.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase) =>
                [TraditionalChinese, Japanese, SimplifiedChinese, Korean],
            _ when cultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase) =>
                [SimplifiedChinese, TraditionalChinese, Japanese, Korean],
            _ when cultureName.StartsWith("ko", StringComparison.OrdinalIgnoreCase) =>
                [Korean, Japanese, SimplifiedChinese, TraditionalChinese],

            // Japanese first for other languages: most CJK game titles in the library are Japanese.
            _ => [Japanese, SimplifiedChinese, TraditionalChinese, Korean],
        };

        return groups.SelectMany(g => g).ToList();
    }

    public static FontFallback[] CreateFallbacks(string cultureName) =>
        CjkFallbackOrder(cultureName).Select(name => new FontFallback { FontFamily = new FontFamily(name) }).ToArray();
}
