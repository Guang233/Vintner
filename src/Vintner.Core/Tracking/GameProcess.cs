using Vintner.Core.Launching;

namespace Vintner.Core.Tracking;

/// <summary>One process belonging to a launched game (or its infrastructure).</summary>
/// <param name="Pid">OS process id.</param>
/// <param name="Name">Executable file name, e.g. <c>Game.exe</c> or <c>wineserver</c>.</param>
/// <param name="CommandLine">Full command line when available (diagnostics only).</param>
public sealed record ProcessEntry(int Pid, string Name, string? CommandLine = null);

public sealed record GameProcessStartInfo(LaunchPlan Plan, Guid SessionId, string LogFilePath);

/// <summary>
/// A launched game: the root process plus everything it spawned, tracked by a
/// platform-specific mechanism (cgroup, environment marker, job object).
/// </summary>
public interface IGameProcess : IAsyncDisposable
{
    Guid SessionId { get; }

    /// <summary>Short identifier of the tracking mechanism, stored with the session.</summary>
    string TrackingMethod { get; }

    /// <summary>All processes currently belonging to the launch. Empty once everything exited.</summary>
    IReadOnlyList<ProcessEntry> Snapshot();

    /// <summary>Exit code of the root process, once it has exited and if known.</summary>
    int? ExitCode { get; }

    /// <summary>Asks the game to exit, then force-kills whatever remains after <paramref name="gracePeriod"/>.</summary>
    Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default);
}

/// <summary>Starts and re-attaches to game processes. Implemented per platform.</summary>
public interface IGameProcessHost
{
    Task<IGameProcess> StartAsync(GameProcessStartInfo startInfo, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds a launch that is still running after Vintner restarted (FR-PT-02), or null.
    /// </summary>
    /// <param name="sessionId">The session whose processes to find.</param>
    /// <param name="trackingMethod">The method recorded when the session started.</param>
    /// <param name="installDirectory">The game's install directory (used by path-based tracking).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IGameProcess?> TryReattachAsync(
        Guid sessionId,
        string? trackingMethod,
        string? installDirectory,
        CancellationToken cancellationToken = default);
}
