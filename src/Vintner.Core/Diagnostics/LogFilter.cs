using System.Globalization;

namespace Vintner.Core.Diagnostics;

/// <summary>Log priorities, as in Android's logcat (V D I W E F, S = silent).</summary>
public enum LogPriority
{
    Verbose,
    Debug,
    Info,
    Warn,
    Error,
    Fatal,
    Silent,
}

/// <summary>
/// Which priorities are written per tag, in logcat's filter syntax (docs/02-architecture.md §6.2):
/// <c>Launching:V Steam:D *:I</c>. Later entries win; <c>*</c> sets the default.
/// </summary>
public sealed class LogFilter
{
    private readonly Dictionary<string, LogPriority> _tags;

    private LogFilter(LogPriority defaultPriority, Dictionary<string, LogPriority> tags)
    {
        Default = defaultPriority;
        _tags = tags;
    }

    public static LogFilter Standard { get; } = new(LogPriority.Info, new Dictionary<string, LogPriority>(StringComparer.OrdinalIgnoreCase));

    public LogPriority Default { get; }

    public IReadOnlyDictionary<string, LogPriority> Tags => _tags;

    /// <summary>Applies <paramref name="specs"/> in order on top of <paramref name="defaultPriority"/>; malformed entries are ignored.</summary>
    public static LogFilter Parse(LogPriority defaultPriority, params string?[] specs)
    {
        ArgumentNullException.ThrowIfNull(specs);
        var priority = defaultPriority;
        var tags = new Dictionary<string, LogPriority>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in specs)
        {
            foreach (var entry in (spec ?? string.Empty).Split([' ', ',', ';', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = entry.LastIndexOf(':');
                if (colon <= 0 || colon != entry.Length - 2 || !TryParseLetter(entry[^1], out var level))
                {
                    continue;
                }

                var tag = entry[..colon];
                if (tag == "*")
                {
                    priority = level;
                    tags.Clear();
                }
                else
                {
                    tags[tag] = level;
                }
            }
        }

        return new LogFilter(priority, tags);
    }

    /// <summary>Validates user input: every entry must be <c>Tag:L</c>.</summary>
    public static bool IsValid(string? spec) =>
        (spec ?? string.Empty).Split([' ', ',', ';', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries)
        .All(e => e.Length >= 3 && e[^2] == ':' && TryParseLetter(e[^1], out _) && e[..^2].Length > 0);

    public LogPriority For(string tag) => _tags.TryGetValue(tag, out var level) ? level : Default;

    public bool Allows(string tag, LogPriority priority) => priority != LogPriority.Silent && priority >= For(tag);

    /// <summary>The lowest priority any tag lets through (what must be captured at all).</summary>
    public LogPriority Lowest => _tags.Values.Append(Default).Min();

    public static char Letter(LogPriority priority) => "VDIWEFS"[(int)priority];

    public static bool TryParseLetter(char letter, out LogPriority priority)
    {
        var index = "VDIWEFS".IndexOf(char.ToUpperInvariant(letter), StringComparison.Ordinal);
        priority = index < 0 ? LogPriority.Info : (LogPriority)index;
        return index >= 0;
    }

    public override string ToString() =>
        string.Join(' ', _tags.Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.Key}:{Letter(t.Value)}")).Append($"*:{Letter(Default)}"));
}

/// <summary>Short tags for log sources (logcat style) derived from the logger category.</summary>
public static class LogTags
{
    public const string App = "App";

    /// <summary>
    /// <c>Vintner.Core.Steam.SteamService</c> → <c>Steam</c>, <c>Vintner.Platform.Linux.Processes.X</c> → <c>Processes</c>,
    /// UI code → <c>UI</c>, framework categories → <c>Host</c>/<c>Database</c>/<c>Http</c>.
    /// </summary>
    public static string For(string? category)
    {
        if (string.IsNullOrEmpty(category))
        {
            return App;
        }

        var parts = category.Split('.');
        return parts switch
        {
            ["Vintner", "Core" or "Infrastructure", var module, ..] when parts.Length > 3 => module,
            ["Vintner", "Platform", _, var module, ..] when parts.Length > 4 => module,
            ["Vintner", "ViewModels" or "Views" or "Services" or "Controls", ..] => "UI",
            ["Vintner", ..] => App,
            ["Microsoft", "EntityFrameworkCore", ..] => "Database",
            ["Microsoft", "Hosting" or "Extensions", ..] => "Host",
            ["System", "Net", "Http", ..] => "Http",
            [var first, ..] => first,
            _ => App,
        };
    }
}
