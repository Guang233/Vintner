using System.Globalization;
using System.Text;

namespace Vintner.Core.Installation;

/// <summary>An installed program from the <c>Uninstall</c> registry key.</summary>
public sealed record UninstallEntry(string Key, string? DisplayName, string? InstallLocation, string? DisplayIcon, string? UninstallString);

/// <summary>Reads Wine's text registry files (<c>system.reg</c>, <c>user.reg</c>).</summary>
public static class WineRegistry
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
    private const string UninstallKey32 = @"Software\Wow6432Node\Microsoft\Windows\CurrentVersion\Uninstall\";

    /// <summary>String values of every key, by key path (backslashes unescaped).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var keys = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('['))
            {
                var end = line.LastIndexOf(']');
                if (end > 0)
                {
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    keys[Unescape(line[1..end])] = current;
                }

                continue;
            }

            if (current is null || !line.StartsWith('"') && !line.StartsWith('@'))
            {
                continue;
            }

            string name;
            int position;
            if (line.StartsWith('@'))
            {
                name = string.Empty;
                position = 1;
            }
            else
            {
                (name, position) = ReadQuoted(line, 0);
            }

            if (position < line.Length && line[position] == '=' && position + 1 < line.Length && line[position + 1] == '"')
            {
                current[name] = ReadQuoted(line, position + 1).Value;
            }
            else if (position + 4 < line.Length && line.AsSpan(position).StartsWith("=str(2):\"", StringComparison.Ordinal))
            {
                current[name] = ReadQuoted(line, position + 8).Value;
            }
        }

        return keys;
    }

    /// <summary>Programs registered for uninstallation (64- and 32-bit views).</summary>
    public static IReadOnlyList<UninstallEntry> Uninstall(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var entries = new List<UninstallEntry>();
        foreach (var (key, values) in keys)
        {
            var prefix = key.StartsWith(UninstallKey, StringComparison.OrdinalIgnoreCase) ? UninstallKey
                : key.StartsWith(UninstallKey32, StringComparison.OrdinalIgnoreCase) ? UninstallKey32
                : null;
            if (prefix is null || key.Length == prefix.Length || key.IndexOf('\\', prefix.Length) >= 0)
            {
                continue;
            }

            entries.Add(new UninstallEntry(
                key[prefix.Length..],
                values.GetValueOrDefault("DisplayName"),
                NullIfEmpty(values.GetValueOrDefault("InstallLocation")),
                NullIfEmpty(values.GetValueOrDefault("DisplayIcon")),
                NullIfEmpty(values.GetValueOrDefault("UninstallString"))));
        }

        return entries;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Reads a quoted string starting at <paramref name="start"/>; returns the value and the index after the closing quote.</summary>
    internal static (string Value, int Next) ReadQuoted(string line, int start)
    {
        var sb = new StringBuilder();
        var i = start + 1;
        while (i < line.Length && line[i] != '"')
        {
            if (line[i] == '\\' && i + 1 < line.Length)
            {
                i = AppendEscape(line, i + 1, sb);
                continue;
            }

            sb.Append(line[i++]);
        }

        return (sb.ToString(), Math.Min(i + 1, line.Length));
    }

    internal static string Unescape(string text)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i = AppendEscape(text, i + 1, sb);
                continue;
            }

            sb.Append(text[i++]);
        }

        return sb.ToString();
    }

    /// <summary>Handles the character(s) after a backslash; returns the next index.</summary>
    private static int AppendEscape(string text, int i, StringBuilder sb)
    {
        var c = text[i];
        switch (c)
        {
            case 'x':
                var digits = 0;
                while (digits < 4 && i + 1 + digits < text.Length && Uri.IsHexDigit(text[i + 1 + digits]))
                {
                    digits++;
                }

                if (digits == 0)
                {
                    sb.Append('x');
                    return i + 1;
                }

                sb.Append((char)int.Parse(text.AsSpan(i + 1, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                return i + 1 + digits;
            case 'n':
                sb.Append('\n');
                return i + 1;
            case 'r':
                sb.Append('\r');
                return i + 1;
            case 't':
                sb.Append('\t');
                return i + 1;
            case 'a' or 'b' or 'v' or 'f' or 'e':
                sb.Append(c switch { 'a' => '\a', 'b' => '\b', 'v' => '\v', 'f' => '\f', _ => '\e' });
                return i + 1;
            case >= '0' and <= '7':
                var value = 0;
                var length = 0;
                for (; length < 3 && i + length < text.Length && text[i + length] is >= '0' and <= '7'; length++)
                {
                    value = (value * 8) + text[i + length] - '0';
                }

                sb.Append((char)value);
                return i + length;
            default:
                sb.Append(c);
                return i + 1;
        }
    }
}
