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

    public bool IsEmpty =>
        WorkingDirectory is null && (Environment is null || Environment.Count == 0)
                                 && string.IsNullOrWhiteSpace(ExtraArguments) && string.IsNullOrWhiteSpace(CommandTemplate);

    public bool Equals(LaunchSettings? other) =>
        other is not null
        && WorkingDirectory == other.WorkingDirectory
        && ExtraArguments == other.ExtraArguments
        && CommandTemplate == other.CommandTemplate
        && EnvironmentEquals(Environment, other.Environment);

    public override int GetHashCode() => HashCode.Combine(WorkingDirectory, ExtraArguments, CommandTemplate, Environment?.Count ?? 0);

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
