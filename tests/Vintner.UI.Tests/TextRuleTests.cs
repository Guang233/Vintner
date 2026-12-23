using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Vintner.UI.Tests;

/// <summary>
/// Writing rules for interface text: pieces of information are
/// never joined with "·", and all three languages have the same strings.
/// </summary>
public sealed partial class TextRuleTests
{
    private static readonly string[] Languages = ["Strings.resx", "Strings.zh-Hans.resx", "Strings.ja.resx"];

    private static Dictionary<string, string> Load(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Vintner.slnx")))
        {
            dir = dir.Parent;
        }

        var path = Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."), "src", "Vintner", "Localization", file);
        return XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? string.Empty, StringComparer.Ordinal);
    }

    [Fact]
    public void No_string_joins_information_with_a_middle_dot()
    {
        var offending = Languages
            .SelectMany(file => Load(file).Where(e => e.Value.Contains('·', StringComparison.Ordinal)).Select(e => $"{file}: {e.Key} = {e.Value}"))
            .ToList();
        Assert.Empty(offending);
    }

    [Fact]
    public void Every_language_has_the_same_strings()
    {
        var english = Load(Languages[0]).Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var file in Languages.Skip(1))
        {
            var keys = Load(file).Keys.ToHashSet(StringComparer.Ordinal);
            Assert.Empty(english.Except(keys));
            Assert.Empty(keys.Except(english));
        }
    }

    [Fact]
    public void Every_language_uses_the_same_placeholders()
    {
        static string Placeholders(string text) => string.Join(' ', Placeholder().Matches(text)
            .Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

        var english = Load(Languages[0]);
        var different = Languages.Skip(1)
            .SelectMany(file => Load(file).Where(e => Placeholders(e.Value) != Placeholders(english[e.Key])).Select(e => $"{file}: {e.Key} = {e.Value}"))
            .ToList();
        Assert.Empty(different);
    }

    // The name in "{count}" and in "{count:game|games}".
    [GeneratedRegex(@"\{(\w+)(?::[^}|]*\|[^}]*)?\}")]
    private static partial Regex Placeholder();
}
