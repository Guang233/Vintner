namespace Vintner.Core.Tracking;

public sealed class TrackingOptions
{
    /// <summary>How often processes are sampled.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long no game process may be seen before the session ends. Bridges the gap
    /// when a launcher exits before the real game process appears.
    /// </summary>
    public TimeSpan EndDebounce { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long to wait for a game process when only infrastructure is running.</summary>
    public TimeSpan LaunchTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Launch timeout for Wine/Proton games: the first run creates the prefix and umu may
    /// download the Steam Linux Runtime.
    /// </summary>
    public TimeSpan RunnerLaunchTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Launch timeout for Steam games: Steam may start, update the game or install
    /// prerequisites first. The user can cancel the wait at any time.
    /// </summary>
    public TimeSpan SteamLaunchTimeout { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How often a running session is persisted (NFR-REL-02).</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>A gap between two samples longer than this is treated as system suspend.</summary>
    public TimeSpan SuspendThreshold { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Grace period between asking the game to stop and killing it.</summary>
    public TimeSpan StopGracePeriod { get; set; } = TimeSpan.FromSeconds(10);
}

public enum MonitorPhase
{
    /// <summary>Process started, no game process observed yet.</summary>
    Launching,

    /// <summary>A game process has been observed; the session clock is running.</summary>
    Running,

    Ended,
}

public enum MonitorEndReason
{
    None,

    /// <summary>All game processes exited.</summary>
    Exited,

    /// <summary>Everything exited (or timed out) before any game process appeared.</summary>
    NeverStarted,
}

/// <summary>
/// Pure state machine deciding when a session starts and ends from periodic process
/// samples (docs/modules/05-launch-and-tracking.md §3.3, docs/modules/08-playtime.md §1.3).
/// </summary>
public sealed class SessionMonitor
{
    private readonly TrackingOptions _options;
    private readonly TimeSpan _launchTimeout;
    private readonly DateTimeOffset _launchedAt;
    private DateTimeOffset? _previousSample;
    private DateTimeOffset _lastGameSeen;

    public SessionMonitor(TrackingOptions options, DateTimeOffset launchedAt, TimeSpan? launchTimeout = null)
    {
        _options = options;
        _launchedAt = launchedAt;
        _launchTimeout = launchTimeout ?? options.LaunchTimeout;
    }

    /// <summary>Creates a monitor for a session that was already running (re-attach after restart).</summary>
    public static SessionMonitor ForRunningSession(TrackingOptions options, DateTimeOffset startedAt, TimeSpan alreadyPaused, DateTimeOffset now)
    {
        var monitor = new SessionMonitor(options, startedAt)
        {
            Phase = MonitorPhase.Running,
            StartedAt = startedAt,
            PausedDuration = alreadyPaused,
        };
        monitor._lastGameSeen = now;
        monitor._previousSample = now;
        return monitor;
    }

    public MonitorPhase Phase { get; private set; } = MonitorPhase.Launching;

    public MonitorEndReason EndReason { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Time excluded from the session because the system was suspended.</summary>
    public TimeSpan PausedDuration { get; private set; }

    /// <summary>Game processes in the most recent sample.</summary>
    public IReadOnlyList<ProcessEntry> LastGameProcesses { get; private set; } = [];

    /// <summary>Played time so far (or total once ended).</summary>
    public TimeSpan PlayedDuration(DateTimeOffset now)
    {
        if (StartedAt is null)
        {
            return TimeSpan.Zero;
        }

        var end = EndedAt ?? now;
        var played = end - StartedAt.Value - PausedDuration;
        return played < TimeSpan.Zero ? TimeSpan.Zero : played;
    }

    /// <summary>Feeds one sample. Returns true when the phase changed.</summary>
    public bool Observe(IReadOnlyList<ProcessEntry> processes, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(processes);
        if (Phase == MonitorPhase.Ended)
        {
            return false;
        }

        if (_previousSample is { } previous && Phase == MonitorPhase.Running)
        {
            var gap = now - previous;
            if (gap > _options.SuspendThreshold)
            {
                // The machine (or Vintner) was suspended; don't count the gap.
                PausedDuration += gap - _options.PollInterval;
                _lastGameSeen = now;
            }
        }

        _previousSample = now;
        var games = ProcessClassifier.GameProcesses(processes).ToList();
        LastGameProcesses = games;

        switch (Phase)
        {
            case MonitorPhase.Launching when games.Count > 0:
                Phase = MonitorPhase.Running;
                StartedAt = now;
                _lastGameSeen = now;
                return true;

            case MonitorPhase.Launching when processes.Count == 0 || now - _launchedAt > _launchTimeout:
                Phase = MonitorPhase.Ended;
                EndReason = MonitorEndReason.NeverStarted;
                EndedAt = now;
                return true;

            case MonitorPhase.Running when games.Count > 0:
                _lastGameSeen = now;
                return false;

            case MonitorPhase.Running when processes.Count == 0 || now - _lastGameSeen >= _options.EndDebounce:
                Phase = MonitorPhase.Ended;
                EndReason = MonitorEndReason.Exited;

                // Everything exited: the game ran until some point after the previous sample, so
                // count up to now (at most one poll interval too much). If only launchers/helpers
                // remain, the game was last seen at _lastGameSeen.
                EndedAt = processes.Count == 0 ? now : _lastGameSeen;
                return true;

            default:
                return false;
        }
    }
}
