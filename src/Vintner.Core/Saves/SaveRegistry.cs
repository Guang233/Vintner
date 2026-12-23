using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vintner.Core.Installation;
using Vintner.Core.Prefixes;

namespace Vintner.Core.Saves;

/// <summary>Reaches the registry of a prefix through Wine; only available where there are prefixes.</summary>
public interface IPrefixRegistry
{
    /// <summary>Waits (not for long) until Wine has written the registry to its files.</summary>
    Task FlushAsync(Prefix prefix, CancellationToken cancellationToken = default);

    /// <summary>Merges a <c>.reg</c> file into the registry.</summary>
    Task ImportAsync(Prefix prefix, string file, CancellationToken cancellationToken = default);
}

/// <summary>A key of <c>user.reg</c>.</summary>
/// <param name="Values">Lines of a <c>.reg</c> file.</param>
internal sealed record RegistryKey(string Path, DateTime ModifiedUtc, IReadOnlyList<string> Values);

/// <summary>
/// Saves in the Windows registry (docs/modules/10-saves.md §2): keys below
/// <c>HKEY_CURRENT_USER\Software</c>, read from the prefix's <c>user.reg</c> and kept as <c>.reg</c> files.
/// </summary>
public static partial class SaveRegistry
{
    public const string Hive = @"HKEY_CURRENT_USER\";
    private const string Header = "Windows Registry Editor Version 5.00";
    private const string Software = @"Software\";

    /// <summary>Deeper keys are saved with this one: <c>Software\Company\Title</c>.</summary>
    private const int Depth = 3;

    /// <summary>More binary data than this is no window position.</summary>
    private const int MuchData = 64;

    /// <summary>These belong to Windows and Wine: never backed up, never written.</summary>
    private static readonly string[] SystemKeys = ["Microsoft", "Wine", "Classes", "Policies", "Wow6432Node"];

    /// <summary>Written by drivers, launchers and browsers inside games; can still be added by hand.</summary>
    private static readonly string[] OtherPrograms =
        ["Winetricks", "Valve", "Khronos", "Intel", "NVIDIA Corporation", "AMD", "ATI Technologies", "Chromium", "Google", "Edge", "Thrustmaster", "AppDataLow", "Epic Games"];

    /// <summary>A key games may keep saves in.</summary>
    public static bool IsAllowed(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Split('\\');
        return parts.Length >= 2 && parts[0].Equals("Software", StringComparison.OrdinalIgnoreCase)
                                 && !SystemKeys.Contains(parts[1], StringComparer.OrdinalIgnoreCase)
                                 && parts.All(p => p.Trim().Length > 0) && !path.Any(char.IsControl);
    }

    /// <summary>The key as copied from regedit or a website; null when saves cannot be there.</summary>
    public static string? Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var path = text.Trim().Trim('[', '"').TrimEnd('\\');
        var hive = path.IndexOf("HKEY_", StringComparison.OrdinalIgnoreCase);
        path = hive > 0 ? path[hive..] : path; // "Computer\HKEY_…"
        foreach (var prefix in new[] { Hive, @"HKCU\" })
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                path = path[prefix.Length..];
            }
        }

        return IsAllowed(path) ? path : null;
    }

    public static bool IsInside(string path, string parent)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(parent);
        return path.Equals(parent, StringComparison.OrdinalIgnoreCase) || path.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Keys of programs, to choose from.</summary>
    public static IReadOnlyList<string> Programs(string file) =>
        [.. WithoutNested(Read(file).Where(k => k.Values.Count > 0).Select(k => Cut(k.Path))).Where(p => !IsOtherProgram(p))];

    /// <summary>Number of values in a key and below it.</summary>
    public static int Count(string file, string path) => Read(file).Where(k => IsInside(k.Path, path)).Sum(k => k.Values.Count);

    /// <summary>Keys written since a moment.</summary>
    public static IReadOnlyList<SaveCandidate> Scan(string file, DateTimeOffset since)
    {
        var keys = Read(file);
        var changed = keys.Where(k => k.ModifiedUtc >= since.UtcDateTime && k.Values.Count > 0 && !IsOtherProgram(k.Path)).Select(k => Cut(k.Path));
        return [.. WithoutNested(changed).Select(path =>
            new SaveCandidate(new SaveLocation(SaveRoot.Registry, path), keys.Where(k => IsInside(k.Path, path)).Any(LooksLikeSave)))];
    }

    /// <summary>A key with everything below it as a <c>.reg</c> file; null when it does not exist or is empty.</summary>
    public static string? Export(string file, string path)
    {
        var keys = Read(file).Where(k => IsInside(k.Path, path)).ToList();
        if (keys.Sum(k => k.Values.Count) == 0)
        {
            return null;
        }

        var text = new StringBuilder(Header).Append("\r\n");
        foreach (var key in keys)
        {
            text.Append("\r\n[").Append(Hive).Append(key.Path).Append("]\r\n");
            foreach (var value in key.Values)
            {
                text.Append(value).Append("\r\n");
            }
        }

        return text.Append("\r\n").ToString();
    }

    /// <summary>Whether a <c>.reg</c> file (from an archive of unknown origin) only adds to this key and those below it.</summary>
    public static bool OnlyTouches(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Split('\r', '\n');
        return IsAllowed(path) && lines[0] == Header && !text.Contains('\0', StringComparison.Ordinal)
               && lines.Select(l => l.TrimStart()).Where(l => l.StartsWith('['))
                   .All(l => l.EndsWith(']') && l.StartsWith("[" + Hive, StringComparison.Ordinal) && IsInside(l[(Hive.Length + 1)..^1], path));
    }

    internal static IReadOnlyList<RegistryKey> Read(string file)
    {
        if (!File.Exists(file))
        {
            return [];
        }

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>The keys of Wine's text format below <c>Software</c>, without those of Windows and Wine.</summary>
    internal static IReadOnlyList<RegistryKey> Parse(string text)
    {
        var keys = new List<RegistryKey>();
        List<string>? values = null;
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.StartsWith('['))
            {
                values = null;
                var end = line.LastIndexOf(']');
                if (end > 0 && WineRegistry.Unescape(line[1..end]) is var path && IsAllowed(path))
                {
                    values = [];
                    _ = long.TryParse(line.AsSpan(end + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds);
                    keys.Add(new RegistryKey(path, DateTime.UnixEpoch.AddSeconds(Math.Clamp(seconds, 0, uint.MaxValue)), values));
                }
            }
            else if (values is null)
            {
                continue;
            }
            else if (line.StartsWith("#time=", StringComparison.Ordinal)
                     && long.TryParse(line.AsSpan(6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var ticks) && ticks is > 0 and < 0x24C85A5ED1C0000)
            {
                keys[^1] = keys[^1] with { ModifiedUtc = DateTime.FromFileTimeUtc(ticks) };
            }
            else if (line.StartsWith('"') || line.StartsWith('@'))
            {
                // Long binary values go over several lines.
                while (line.EndsWith('\\') && i + 1 < lines.Length)
                {
                    line = line[..^1] + lines[++i].Trim();
                }

                if (ToRegValue(line) is { } value)
                {
                    values.Add(value);
                }
            }
        }

        return keys;
    }

    /// <summary>
    /// A value as regedit writes it. Wine's files differ in strings: characters outside ASCII are
    /// escaped, and <c>str(2)</c> and <c>str(7)</c> are readable where regedit has bytes.
    /// </summary>
    private static string? ToRegValue(string line)
    {
        var (name, next) = line.StartsWith('@') ? (null, 1) : WineRegistry.ReadQuoted(line, 0);
        if (next >= line.Length || line[next] != '=')
        {
            return null;
        }

        var left = (name is null ? "@" : $"\"{RegFile.Escape(name)}\"") + "=";
        var data = line[(next + 1)..];
        if (data.StartsWith('"'))
        {
            var text = WineRegistry.ReadQuoted(data, 0).Value;
            return left + (text.Any(char.IsControl) ? Bytes(1, text) : $"\"{RegFile.Escape(text)}\"");
        }

        return TypedString().Match(data) is { Success: true } typed
            ? left + Bytes(int.Parse(typed.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture), WineRegistry.ReadQuoted(data, typed.Length - 1).Value)
            : left + data;
    }

    /// <summary>A string as bytes, with the final zero that Wine leaves out.</summary>
    private static string Bytes(int type, string text) =>
        $"hex({type:x}):" + string.Join(',', Encoding.Unicode.GetBytes(text + '\0').Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    private static bool LooksLikeSave(RegistryKey key) =>
        SaveWords().IsMatch(key.Path[Software.Length..])
        || key.Values.Where(v => !v.StartsWith("\"unity.", StringComparison.OrdinalIgnoreCase) && !v.StartsWith("\"Screenmanager", StringComparison.OrdinalIgnoreCase))
            .Any(v => SaveWords().IsMatch(v[..Math.Max(0, v.IndexOf('=', StringComparison.Ordinal))]) || (v.Contains("=hex:", StringComparison.Ordinal) && v.Count(c => c == ',') >= MuchData));

    private static bool IsOtherProgram(string path) => OtherPrograms.Contains(path.Split('\\')[1], StringComparer.OrdinalIgnoreCase);

    private static string Cut(string path) => string.Join('\\', path.Split('\\').Take(Depth));

    private static IEnumerable<string> WithoutNested(IEnumerable<string> paths)
    {
        var all = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return all.Where(p => !all.Any(o => o.Length < p.Length && IsInside(p, o))).Order(StringComparer.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^str\(([0-9a-f]+)\):""")]
    private static partial Regex TypedString();

    [GeneratedRegex("save|flag|clear|progress|score|unlock|セーブ|フラグ|存档|進行", RegexOptions.IgnoreCase)]
    private static partial Regex SaveWords();
}
