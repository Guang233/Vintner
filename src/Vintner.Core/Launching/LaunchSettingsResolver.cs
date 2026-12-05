namespace Vintner.Core.Launching;

/// <summary>The result of merging all launch settings layers.</summary>
public sealed record EffectiveLaunchSettings
{
    public string? WorkingDirectory { get; init; }

    /// <summary>Variables to set (after removals were applied).</summary>
    public IReadOnlyDictionary<string, string> EnvironmentSet { get; init; } = new Dictionary<string, string>();

    /// <summary>Variables explicitly removed by some layer.</summary>
    public IReadOnlySet<string> EnvironmentRemove { get; init; } = new HashSet<string>();

    /// <summary>Extra argument strings, outermost layer first.</summary>
    public IReadOnlyList<string> ExtraArguments { get; init; } = [];

    public string? CommandTemplate { get; init; }

    public string? Locale { get; init; }

    public bool GameMode { get; init; }

    public bool MangoHud { get; init; }

    public bool Gamescope { get; init; }

    public string? GamescopeArguments { get; init; }

    /// <summary>
    /// Which layer provided each value. Keys: <c>WorkingDirectory</c>, <c>CommandTemplate</c>,
    /// <c>env:NAME</c>. Used for the "inherited from" hints and the launch preview.
    /// </summary>
    public IReadOnlyDictionary<string, LaunchLayer> Sources { get; init; } = new Dictionary<string, LaunchLayer>();
}

public static class LaunchSettingsResolver
{
    public const string WorkingDirectoryKey = "WorkingDirectory";
    public const string CommandTemplateKey = "CommandTemplate";
    public const string LocaleKey = "Locale";

    public static string EnvironmentKey(string name) => "env:" + name;

    /// <summary>Merges layers ordered from outermost (global) to innermost (profile).</summary>
    public static EffectiveLaunchSettings Resolve(IEnumerable<(LaunchLayer Layer, LaunchSettings? Settings)> layers)
    {
        string? workingDirectory = null;
        string? template = null;
        string? locale = null;
        bool? gameMode = null, mangoHud = null, gamescope = null;
        string? gamescopeArguments = null;
        var set = new Dictionary<string, string>(StringComparer.Ordinal);
        var remove = new HashSet<string>(StringComparer.Ordinal);
        var arguments = new List<string>();
        var sources = new Dictionary<string, LaunchLayer>(StringComparer.Ordinal);

        foreach (var (layer, settings) in layers)
        {
            if (settings is null)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(settings.WorkingDirectory))
            {
                workingDirectory = settings.WorkingDirectory;
                sources[WorkingDirectoryKey] = layer;
            }

            if (!string.IsNullOrWhiteSpace(settings.CommandTemplate))
            {
                template = settings.CommandTemplate;
                sources[CommandTemplateKey] = layer;
            }

            if (!string.IsNullOrWhiteSpace(settings.Locale))
            {
                locale = settings.Locale;
                sources[LocaleKey] = layer;
            }

            gameMode = settings.GameMode ?? gameMode;
            mangoHud = settings.MangoHud ?? mangoHud;
            gamescope = settings.Gamescope ?? gamescope;
            gamescopeArguments = string.IsNullOrWhiteSpace(settings.GamescopeArguments) ? gamescopeArguments : settings.GamescopeArguments;

            if (!string.IsNullOrWhiteSpace(settings.ExtraArguments))
            {
                arguments.Add(settings.ExtraArguments);
            }

            if (settings.Environment is not null)
            {
                foreach (var (name, value) in settings.Environment)
                {
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    if (value is null)
                    {
                        set.Remove(name);
                        remove.Add(name);
                    }
                    else
                    {
                        set[name] = value;
                        remove.Remove(name);
                    }

                    sources[EnvironmentKey(name)] = layer;
                }
            }
        }

        return new EffectiveLaunchSettings
        {
            WorkingDirectory = workingDirectory,
            CommandTemplate = template,
            Locale = locale,
            GameMode = gameMode ?? false,
            MangoHud = mangoHud ?? false,
            Gamescope = gamescope ?? false,
            GamescopeArguments = gamescopeArguments,
            EnvironmentSet = set,
            EnvironmentRemove = remove,
            ExtraArguments = arguments,
            Sources = sources,
        };
    }
}
