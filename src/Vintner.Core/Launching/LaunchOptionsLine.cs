using System.Text.RegularExpressions;

namespace Vintner.Core.Launching;

/// <summary>
/// A Steam-style launch options line taken apart for the graphical editor
/// (docs/modules/05-launch-and-tracking.md §2.3.1):
/// <c>ENV=1 … [outer wrappers] [gamescope ARGS --] [wrappers] %command% ARGS</c>.
/// Everything the editor does not know (other variables, wrappers, gamescope flags, game arguments)
/// is kept in place, so switching an option never loses what the user typed.
/// </summary>
public sealed partial class LaunchOptionsLine
{
    public const string GamescopeProgram = "gamescope";

    /// <summary>Leading <c>NAME=value</c> assignments, in order.</summary>
    public List<KeyValuePair<string, string>> Environment { get; } = [];

    /// <summary>Programs (with their arguments) placed before gamescope; they wrap gamescope itself.</summary>
    public List<string> OuterWrappers { get; } = [];

    /// <summary>The gamescope program as written (a name or a path).</summary>
    public string GamescopeCommand { get; set; } = GamescopeProgram;

    public bool Gamescope { get; set; }

    /// <summary>Gamescope's own arguments, before <c>--</c>.</summary>
    public List<string> GamescopeArguments { get; } = [];

    /// <summary>Wrappers of the game, inside gamescope when it is used: <c>gamemoderun</c>, <c>mangohud</c>, …</summary>
    public List<string> Wrappers { get; } = [];

    /// <summary>Arguments after <c>%command%</c>, passed to the game.</summary>
    public List<string> Arguments { get; } = [];

    public bool IsEmpty =>
        Environment.Count == 0 && OuterWrappers.Count == 0 && !Gamescope && Wrappers.Count == 0 && Arguments.Count == 0;

    /// <summary>Takes <paramref name="text"/> apart; without <c>%command%</c> everything is a game argument, as in Steam.</summary>
    /// <exception cref="FormatException">Unbalanced quotes.</exception>
    public static LaunchOptionsLine Parse(string? text)
    {
        var line = new LaunchOptionsLine();
        var words = ShellWords.Split(text);
        var command = -1;
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i] == CommandTemplate.Placeholder)
            {
                command = i;
                break;
            }
        }

        if (command < 0)
        {
            line.Arguments.AddRange(words);
            return line;
        }

        var position = 0;
        while (position < command && Assignment().Match(words[position]) is { Success: true } match)
        {
            line.Environment.Add(new(match.Groups["name"].Value, match.Groups["value"].Value));
            position++;
        }

        var prefix = words.Skip(position).Take(command - position).ToList();
        var gamescope = prefix.FindIndex(IsGamescope);
        if (gamescope < 0)
        {
            line.Wrappers.AddRange(prefix);
        }
        else
        {
            line.OuterWrappers.AddRange(prefix.Take(gamescope));
            line.Gamescope = true;
            line.GamescopeCommand = prefix[gamescope];
            var separator = prefix.IndexOf("--", gamescope + 1);
            var end = separator < 0 ? prefix.Count : separator;
            line.GamescopeArguments.AddRange(prefix.Skip(gamescope + 1).Take(end - gamescope - 1));
            if (separator >= 0)
            {
                line.Wrappers.AddRange(prefix.Skip(separator + 1));
            }
        }

        line.Arguments.AddRange(words.Skip(command + 1));
        return line;
    }

    /// <summary>The line again, quoted so that <see cref="Parse"/> returns the same parts; empty when nothing is set.</summary>
    public override string ToString()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        var words = new List<string>();
        words.AddRange(Environment.Select(kv => $"{kv.Key}={kv.Value}"));
        words.AddRange(OuterWrappers);
        if (Gamescope)
        {
            words.Add(GamescopeCommand);
            words.AddRange(GamescopeArguments);
            words.Add("--");
        }

        words.AddRange(Wrappers);
        return string.Join(' ', words.Select(ShellWords.Quote).Append(CommandTemplate.Placeholder).Concat(Arguments.Select(ShellWords.Quote)));
    }

    // ---- Environment ----
    public string? GetEnvironment(string name)
    {
        for (var i = Environment.Count - 1; i >= 0; i--)
        {
            if (Environment[i].Key == name)
            {
                return Environment[i].Value;
            }
        }

        return null;
    }

    /// <summary>Sets (in place, or appended) or with null removes a variable.</summary>
    public void SetEnvironment(string name, string? value)
    {
        var index = Environment.FindIndex(kv => kv.Key == name);
        Environment.RemoveAll(kv => kv.Key == name);
        if (value is not null)
        {
            Environment.Insert(index < 0 ? Environment.Count : index, new(name, value));
        }
    }

    // ---- Wrappers ----
    public bool HasWrapper(string program) => OuterWrappers.Any(w => IsProgram(w, program)) || Wrappers.Any(w => IsProgram(w, program));

    /// <summary>Adds <paramref name="program"/> as the game's wrapper, after the wrappers listed in <paramref name="before"/>.</summary>
    public void SetWrapper(string program, bool on, params string[] before)
    {
        ArgumentNullException.ThrowIfNull(before);
        if (!on)
        {
            OuterWrappers.RemoveAll(w => IsProgram(w, program));
            Wrappers.RemoveAll(w => IsProgram(w, program));
            return;
        }

        if (HasWrapper(program))
        {
            return;
        }

        var index = 0;
        for (var i = 0; i < Wrappers.Count; i++)
        {
            if (before.Any(b => IsProgram(Wrappers[i], b)))
            {
                index = i + 1;
            }
        }

        Wrappers.Insert(index, program);
    }

    // ---- Gamescope arguments ----

    /// <summary>The value of a gamescope option (<c>-W 1920</c> or <c>--output-width=1920</c>) under any of its names.</summary>
    public string? GetGamescopeValue(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        for (var i = 0; i < GamescopeArguments.Count; i++)
        {
            var word = GamescopeArguments[i];
            if (names.Contains(word, StringComparer.Ordinal))
            {
                return i + 1 < GamescopeArguments.Count ? GamescopeArguments[i + 1] : string.Empty;
            }

            if (names.FirstOrDefault(n => n.StartsWith("--", StringComparison.Ordinal) && word.StartsWith(n + "=", StringComparison.Ordinal)) is { } name)
            {
                return word[(name.Length + 1)..];
            }
        }

        return null;
    }

    /// <summary>Sets an option to <c>names[0] value</c> where it was (or at the end); null removes it.</summary>
    public void SetGamescopeValue(string? value, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var index = RemoveGamescope(names, takesValue: true);
        if (value is not null)
        {
            GamescopeArguments.InsertRange(index < 0 ? GamescopeArguments.Count : index, [names[0], value]);
        }
    }

    public bool HasGamescopeFlag(params string[] names) => GamescopeArguments.Any(a => names.Contains(a, StringComparer.Ordinal));

    public void SetGamescopeFlag(bool on, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var index = RemoveGamescope(names, takesValue: false);
        if (on)
        {
            GamescopeArguments.Insert(index < 0 ? GamescopeArguments.Count : index, names[0]);
        }
    }

    /// <summary>Removes every occurrence of the option; returns where the first one was, or -1.</summary>
    private int RemoveGamescope(string[] names, bool takesValue)
    {
        var first = -1;
        for (var i = 0; i < GamescopeArguments.Count;)
        {
            var word = GamescopeArguments[i];
            var separate = names.Contains(word, StringComparer.Ordinal);
            var joined = takesValue && names.Any(n => n.StartsWith("--", StringComparison.Ordinal) && word.StartsWith(n + "=", StringComparison.Ordinal));
            if (!separate && !joined)
            {
                i++;
                continue;
            }

            first = first < 0 ? i : first;
            var count = separate && takesValue && i + 1 < GamescopeArguments.Count ? 2 : 1;
            GamescopeArguments.RemoveRange(i, count);
        }

        return first;
    }

    private static bool IsGamescope(string word) => IsProgram(word, GamescopeProgram);

    private static bool IsProgram(string word, string program) =>
        string.Equals(Path.GetFileName(word), program, StringComparison.Ordinal);

    [GeneratedRegex("^(?<name>[A-Za-z_][A-Za-z0-9_]*)=(?<value>.*)$", RegexOptions.Singleline)]
    private static partial Regex Assignment();
}
