using System.Xml.Linq;

namespace Vintner.UI.Tests;

/// <summary>
/// Writing rules for interface text (docs/06-ui-design.md §2.1): pieces of information are
/// never joined with "·", and all three languages have the same strings.
/// </summary>
public sealed class TextRuleTests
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
}
