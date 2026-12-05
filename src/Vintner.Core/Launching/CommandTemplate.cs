using System.Text.RegularExpressions;

namespace Vintner.Core.Launching;

/// <summary>
/// Steam-compatible launch options (FR-CFG-04, docs/modules/05-launch-and-tracking.md §2.3):
/// <c>KEY=VALUE … wrapper … %command% args …</c>. Without <c>%command%</c> the whole
/// string is treated as extra arguments, matching Steam's behaviour.
/// </summary>
public sealed partial record CommandTemplate(
    IReadOnlyDictionary<string, string> Environment,
    IReadOnlyList<string> Prefix,
    IReadOnlyList<string> Suffix)
{
    public const string Placeholder = "%command%";

    public static CommandTemplate Empty { get; } = new(new Dictionary<string, string>(), [], []);

    /// <exception cref="FormatException">The template has unbalanced quotes.</exception>
    public static CommandTemplate Parse(string? template)
    {
        var words = ShellWords.Split(template);
        var index = -1;
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i] == Placeholder)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return new CommandTemplate(new Dictionary<string, string>(), [], words);
        }

        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        var position = 0;
        while (position < index && EnvironmentAssignment().Match(words[position]) is { Success: true } match)
        {
            environment[match.Groups["name"].Value] = match.Groups["value"].Value;
            position++;
        }

        return new CommandTemplate(
            environment,
            words.Skip(position).Take(index - position).ToList(),
            words.Skip(index + 1).ToList());
    }

    /// <summary>Wraps <paramref name="command"/> (program + arguments) with the template.</summary>
    public IReadOnlyList<string> Apply(IReadOnlyList<string> command) => [.. Prefix, .. command, .. Suffix];

    [GeneratedRegex("^(?<name>[A-Za-z_][A-Za-z0-9_]*)=(?<value>.*)$", RegexOptions.Singleline)]
    private static partial Regex EnvironmentAssignment();
}
