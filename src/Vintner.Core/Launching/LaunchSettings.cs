namespace Vintner.Core.Launching;

/// <summary>
/// Launch configuration for one layer of the inheritance chain
/// (global → runner → prefix → game → profile, docs/03-data-model.md §3).
/// Every member is optional; null means "inherit from the outer layer".
/// </summary>
public sealed record LaunchSettings
{
    /// <summary>Working directory; relative paths are resolved against the install directory.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Environment variables merged by key, inner layers win. A null value removes
    /// the variable even if an outer layer (or the parent environment) defines it.
    /// </summary>
    public Dictionary<string, string?>? Environment { get; init; }

    /// <summary>Extra arguments in shell-like syntax, appended after outer layers' arguments.</summary>
    public string? ExtraArguments { get; init; }

    /// <summary>Steam-style launch options, e.g. <c>DXVK_HUD=1 gamemoderun %command% -windowed</c>.</summary>
    public string? CommandTemplate { get; init; }

    /// <summary>Locale for the game (<c>LANG</c>/<c>LC_ALL</c>), e.g. <c>ja_JP.UTF-8</c>. Linux only.</summary>
    public string? Locale { get; init; }

    /// <summary><see cref="Locale"/>: keep the desktop's, neither inherited from an outer layer nor guessed from names.</summary>
    public const string NoLocale = "none";

    /// <summary>Run through <c>gamemoderun</c>. Linux only.</summary>
    public bool? GameMode { get; init; }

    /// <summary>Run through <c>mangohud</c>. Linux only.</summary>
    public bool? MangoHud { get; init; }

    /// <summary>Run inside <c>gamescope</c>. Linux only.</summary>
    public bool? Gamescope { get; init; }

    /// <summary>Arguments placed before <c>--</c> in the gamescope command, e.g. <c>-W 1920 -H 1080 -f</c>.</summary>
    public string? GamescopeArguments { get; init; }

    /// <summary>Start the game through a path of ASCII characters only (<see cref="PathAlias"/>). Read from the game's own settings; Linux only.</summary>
    public bool? AsciiPath { get; init; }

    /// <summary>False: fonts that come with the game are not installed in its prefix (<see cref="GameFonts"/>). Read from the game's own settings.</summary>
    public bool? GameFonts { get; init; }

    public bool IsEmpty =>
        WorkingDirectory is null && (Environment is null || Environment.Count == 0)
                                 && string.IsNullOrWhiteSpace(ExtraArguments) && string.IsNullOrWhiteSpace(CommandTemplate)
                                 && Locale is null && GameMode is null && MangoHud is null && Gamescope is null
                                 && GamescopeArguments is null && AsciiPath is null && GameFonts is null;

    public bool Equals(LaunchSettings? other) =>
        other is not null
        && WorkingDirectory == other.WorkingDirectory
        && ExtraArguments == other.ExtraArguments
        && CommandTemplate == other.CommandTemplate
        && Locale == other.Locale
        && GameMode == other.GameMode
        && MangoHud == other.MangoHud
        && Gamescope == other.Gamescope
        && GamescopeArguments == other.GamescopeArguments
        && AsciiPath == other.AsciiPath
        && GameFonts == other.GameFonts
        && EnvironmentEquals(Environment, other.Environment);

    public override int GetHashCode() =>
        HashCode.Combine(WorkingDirectory, ExtraArguments, CommandTemplate, Locale, GameMode, MangoHud, Gamescope, Environment?.Count ?? 0);

    private static bool EnvironmentEquals(Dictionary<string, string?>? a, Dictionary<string, string?>? b)
    {
        if (a is null || a.Count == 0)
        {
            return b is null || b.Count == 0;
        }

        return b is not null && a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }
}

/// <summary>Layers of the launch settings inheritance chain, outermost first.</summary>
public enum LaunchLayer
{
    Global,
    Runner,
    Prefix,
    Game,
    Profile,
}
