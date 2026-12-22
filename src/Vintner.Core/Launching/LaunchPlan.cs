using Vintner.Core.Localization;

namespace Vintner.Core.Launching;

/// <summary>Everything needed to start a game process. Built by <see cref="LaunchPlanBuilder"/>.</summary>
public sealed record LaunchPlan
{
    public required Guid GameId { get; init; }

    public required Guid ProfileId { get; init; }

    public required string GameTitle { get; init; }

    public required string InstallDirectory { get; init; }

    /// <summary>The resolved main executable of the profile (before wrappers).</summary>
    public required string ExecutablePath { get; init; }

    /// <summary>Full argument vector: <c>Command[0]</c> is the program to execute.</summary>
    public required IReadOnlyList<string> Command { get; init; }

    public required string WorkingDirectory { get; init; }

    /// <summary>Variables to add or override on top of Vintner's own environment.</summary>
    public IReadOnlyDictionary<string, string> EnvironmentSet { get; init; } = new Dictionary<string, string>();

    /// <summary>Variables to remove from the inherited environment.</summary>
    public IReadOnlyCollection<string> EnvironmentRemove { get; init; } = [];

    /// <summary>Which settings layer produced each value (for the preview).</summary>
    public IReadOnlyDictionary<string, LaunchLayer> Sources { get; init; } = new Dictionary<string, LaunchLayer>();

    /// <summary>Runner, prefix and fallback information written to the launch log header.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>The game runs through Wine/Proton (startup can take much longer).</summary>
    public bool UsesRunner { get; init; }

    /// <summary>Prefix used, when <see cref="UsesRunner"/>.</summary>
    public Guid? PrefixId { get; init; }

    /// <summary>Runner used, when <see cref="UsesRunner"/>.</summary>
    public string? RunnerId { get; init; }

    /// <summary>Debug launch: Wine/DXVK/VKD3D log everything useful for a bug report (<see cref="LaunchDiagnostics"/>).</summary>
    public bool Debug { get; init; }

    /// <summary>The game wants an ASCII-only path (<see cref="PathAlias"/>).</summary>
    public bool AsciiPath { get; init; }

    /// <summary>Install the fonts that come with the game (<see cref="Launching.GameFonts"/>).</summary>
    public bool InstallGameFonts { get; init; } = true;

    /// <summary>
    /// Set for Steam games: <see cref="Command"/> only asks Steam to start the app and the
    /// game is tracked through Steam (docs/modules/05-launch-and-tracking.md §5).
    /// </summary>
    public int? SteamAppId { get; init; }
}

public enum LaunchError
{
    ExecutableNotFound,
    WorkingDirectoryNotFound,
    InvalidArguments,
    RunnerRequired,
    NoRunnerInstalled,
    RunnerNotFound,
    RunnerTypeMismatch,
    WrapperNotFound,
    SteamNotFound,
    NotInstalled,
    UnsupportedPlatform,
    AlreadyRunning,
    StartFailed,
}

/// <summary>A launch failure with a user-facing, localizable message.</summary>
public sealed class LaunchException : Exception, IHasUserMessage
{
    public LaunchException()
    {
    }

    public LaunchException(string message)
        : base(message)
    {
    }

    public LaunchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public LaunchException(LaunchError error, LocalizableText userMessage, string? detail = null, Exception? innerException = null)
        : base(detail ?? error.ToString(), innerException)
    {
        Error = error;
        UserMessage = userMessage;
    }

    public LaunchError Error { get; }

    public LocalizableText? UserMessage { get; }
}
