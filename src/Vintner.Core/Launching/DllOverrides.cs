using System.Text.RegularExpressions;

namespace Vintner.Core.Launching;

/// <summary>Which version of a DLL Wine loads.</summary>
public enum DllOverrideMode
{
    /// <summary>The game's (or an installed) DLL, Wine's own if that fails: <c>n,b</c>.</summary>
    NativeFirst,

    /// <summary>Wine's own, the game's if there is none: <c>b,n</c>.</summary>
    BuiltinFirst,

    /// <summary>Only the game's: <c>n</c>.</summary>
    NativeOnly,

    /// <summary>Only Wine's: <c>b</c>.</summary>
    BuiltinOnly,

    /// <summary>Not at all: an empty value.</summary>
    Disabled,
}

/// <param name="Name">Without <c>.dll</c>; other extensions stay (<c>winemenubuilder.exe</c>).</param>
public sealed record DllOverride(string Name, DllOverrideMode Mode);

/// <summary>The value of <c>WINEDLLOVERRIDES</c>: <c>version,winmm=n,b;mshtml=</c>.</summary>
public static partial class DllOverrides
{
    /// <summary>The entries in order, one per DLL; a DLL named twice has its last setting. Entries Wine would ignore are left out.</summary>
    public static IReadOnlyList<DllOverride> Parse(string? value)
    {
        var entries = new List<DllOverride>();
        foreach (var part in (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                continue;
            }

            var mode = ParseMode(part[(equals + 1)..]);
            foreach (var name in part[..equals].Split(',').Select(Normalize).OfType<string>())
            {
                entries.RemoveAll(e => Same(e.Name, name));
                entries.Add(new DllOverride(name, mode));
            }
        }

        return entries;
    }

    /// <summary>Null when there is nothing to override.</summary>
    public static string? Format(IEnumerable<DllOverride> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var text = string.Join(';', entries.Select(e => $"{e.Name}={Value(e.Mode)}"));
        return text.Length == 0 ? null : text;
    }

    /// <summary><paramref name="value"/> plus the entries of <paramref name="outer"/> for DLLs it does not name.</summary>
    public static string Merge(string value, string? outer)
    {
        var own = Parse(value);
        var added = Format(Parse(outer).Where(o => !own.Any(e => Same(e.Name, o.Name))));
        return added is null ? value : string.IsNullOrWhiteSpace(value) ? added : value.TrimEnd(';') + ";" + added;
    }

    /// <summary>A DLL's name as Wine expects it, or null when it is none.</summary>
    public static string? Normalize(string? name)
    {
        var text = (name ?? string.Empty).Trim();
        if (text.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^4];
        }

        return NamePattern().IsMatch(text) ? text : null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>As Wine reads it: the first letter of each word counts (<c>native</c>, <c>n</c>).</summary>
    private static DllOverrideMode ParseMode(string value)
    {
        var letters = string.Concat(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => char.ToLowerInvariant(word[0])).Where(c => c is 'n' or 'b').Distinct());
        return letters switch
        {
            "nb" => DllOverrideMode.NativeFirst,
            "bn" => DllOverrideMode.BuiltinFirst,
            "n" => DllOverrideMode.NativeOnly,
            "b" => DllOverrideMode.BuiltinOnly,
            _ => DllOverrideMode.Disabled,
        };
    }

    private static string Value(DllOverrideMode mode) => mode switch
    {
        DllOverrideMode.NativeFirst => "n,b",
        DllOverrideMode.BuiltinFirst => "b,n",
        DllOverrideMode.NativeOnly => "n",
        DllOverrideMode.BuiltinOnly => "b",
        _ => string.Empty,
    };

    [GeneratedRegex(@"^\*?[\w.\-]+$")]
    private static partial Regex NamePattern();
}
