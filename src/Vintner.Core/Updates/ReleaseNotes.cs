using System.Text;
using System.Text.RegularExpressions;

namespace Vintner.Core.Updates;

/// <summary>
/// Release notes as plain text in the user's language: English first, a translation follows after a rule under a
/// heading in its own language. Tables (the downloads) and formatting are left out.
/// </summary>
public static partial class ReleaseNotes
{
    public static string ToText(string? markdown, string language)
    {
        ArgumentNullException.ThrowIfNull(language);
        var sections = Rule().Split((markdown ?? string.Empty).ReplaceLineEndings("\n"));
        var mark = language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "中文"
            : language.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? "日本語" : null;
        var translated = mark is null ? null : sections.FirstOrDefault(s => FirstLine(s) is { } line && line.StartsWith('#') && line.Contains(mark, StringComparison.Ordinal));
        var lines = (translated ?? sections[0]).Trim().Split('\n').AsEnumerable();
        if (translated is not null)
        {
            lines = lines.Skip(1); // the name of the language
        }

        var text = new StringBuilder();
        var pending = new List<string>(); // a heading over nothing but a table is left out with it
        foreach (var line in lines.Select(l => l.TrimEnd()).Where(l => !l.TrimStart().StartsWith('|')))
        {
            if (line.Length == 0)
            {
                if (pending is [.., not ""])
                {
                    pending.Add(line);
                }
                else if (pending.Count == 0 && text.Length > 0)
                {
                    pending.Add(line);
                }
            }
            else if (line.StartsWith('#'))
            {
                pending.Clear();
                if (text.Length > 0)
                {
                    pending.Add(string.Empty);
                }

                pending.Add(Plain(line.TrimStart('#').Trim()));
            }
            else
            {
                pending.ForEach(p => text.Append(p).Append('\n'));
                pending.Clear();
                text.Append(Plain(Bullet().Replace(line, "$1• "))).Append('\n');
            }
        }

        return text.ToString().Trim();
    }

    private static string? FirstLine(string section) => section.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim();

    private static string Plain(string line) => Marks().Replace(Link().Replace(line, "$1"), string.Empty);

    [GeneratedRegex(@"^-{3,}\s*$", RegexOptions.Multiline)]
    private static partial Regex Rule();

    [GeneratedRegex(@"^(\s*)[-*+] ")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\*\*|`")]
    private static partial Regex Marks();
}
