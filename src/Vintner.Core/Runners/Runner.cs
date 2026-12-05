namespace Vintner.Core.Runners;

public enum RunnerType
{
    Proton,
    Wine,
}

public enum RunnerOrigin
{
    /// <summary>Downloaded and installed by Vintner (<c>&lt;data&gt;/runners</c>).</summary>
    Managed,

    /// <summary>Installed through Steam (official Proton or <c>compatibilitytools.d</c>).</summary>
    Steam,

    /// <summary>Installed system-wide (distribution packages, <c>wine</c> in PATH).</summary>
    System,

    /// <summary>A directory the user added manually.</summary>
    Custom,
}

/// <summary>
/// An installed Proton or Wine build (docs/03-data-model.md §2.3). Runners are discovered
/// on the file system every time; only custom paths are persisted (in settings).
/// </summary>
public sealed record Runner
{
    /// <summary>Stable identifier: <c>&lt;type&gt;:&lt;origin&gt;:&lt;directory name&gt;</c>, or <c>wine:system</c>.</summary>
    public required string Id { get; init; }

    public required RunnerType Type { get; init; }

    /// <summary>Series such as <c>GE-Proton</c>, <c>Proton-CachyOS</c>, <c>Valve-Proton</c>, <c>Wine</c>.</summary>
    public required string Family { get; init; }

    /// <summary>Name shown to the user (Steam's <c>display_name</c> or the directory name).</summary>
    public required string DisplayName { get; init; }

    /// <summary>Version text used for ordering (usually the directory name).</summary>
    public required string Version { get; init; }

    /// <summary>Install directory. For <c>wine:system</c> this is empty.</summary>
    public required string Path { get; init; }

    public required RunnerOrigin Origin { get; init; }

    /// <summary>
    /// The program to run: the <c>proton</c> script for Proton, <c>bin/wine</c> (or <c>wine</c>
    /// from PATH) for Wine.
    /// </summary>
    public required string Executable { get; init; }

    /// <summary>The matching wineserver, when known.</summary>
    public string? WineServer { get; init; }

    /// <summary>The matching wine binary, when known (Proton: <c>files/bin/wine</c>).</summary>
    public string? WineBinary { get; init; }

    public bool CanDelete => Origin is RunnerOrigin.Managed or RunnerOrigin.Custom;

    public static string MakeId(RunnerType type, RunnerOrigin origin, string directoryName) =>
        $"{type.ToString().ToLowerInvariant()}:{origin.ToString().ToLowerInvariant()}:{directoryName}";
}
