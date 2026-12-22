using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Settings;

namespace Vintner.Core.Tracking;

/// <summary>Snapshot of a launch that has not finished yet.</summary>
public sealed record ActiveSession(
    Guid GameId,
    Guid SessionId,
    Guid ProfileId,
    MonitorPhase Phase,
    DateTimeOffset LaunchedAt,
    DateTimeOffset? StartedAt,
    TimeSpan PausedDuration,
    string LogPath)
{
    /// <summary>Problems found before the start, e.g. a missing locale (<see cref="LaunchPreparation"/>).</summary>
    public IReadOnlyList<LocalizableText> Warnings { get; init; } = [];

    public TimeSpan PlayedDuration(DateTimeOffset now) =>
        StartedAt is null ? TimeSpan.Zero : Max(now - StartedAt.Value - PausedDuration, TimeSpan.Zero);

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}

public sealed record SessionEndedEventArgs(Guid GameId, PlaySession? Session, MonitorEndReason Reason, int? ExitCode, string LogPath)
{
    /// <summary>What the launch log shows went wrong (<see cref="LaunchLogAnalyzer"/>).</summary>
    public IReadOnlyList<LaunchFinding> Findings { get; init; } = [];
}

/// <summary>
/// Launches games, tracks their processes and records play sessions
/// (docs/modules/05-launch-and-tracking.md, docs/modules/08-playtime.md §1).
/// Events are raised on background threads.
/// </summary>
public sealed partial class GameSessionService : IAsyncDisposable
{
    private readonly IGameRepository _games;
    private readonly IPlaySessionRepository _sessions;
    private readonly IGameProcessHost _host;
    private readonly LaunchLogStore _logs;
    private readonly ISettingsService _settings;
    private readonly TrackingOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<GameSessionService> _logger;
    private readonly ILaunchContextProvider? _contexts;
    private readonly ISystemLocales? _locales;
    private readonly ISteamLaunchProvider? _steam;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Tracked> _active = [];
    private readonly CancellationTokenSource _shutdown = new();
    private int _stopped;

    private readonly string? _aliasRoot;

    public GameSessionService(
        IGameRepository games,
        IPlaySessionRepository sessions,
        IGameProcessHost host,
        LaunchLogStore logs,
        ISettingsService settings,
        TrackingOptions options,
        TimeProvider time,
        ILogger<GameSessionService> logger,
        ILaunchContextProvider? contexts = null,
        ISteamLaunchProvider? steam = null,
        ISystemLocales? locales = null,
        Platform.IAppPaths? paths = null)
    {
        _aliasRoot = paths is null ? null : Path.Combine(paths.DataDirectory, "links");
        _locales = locales;
        _contexts = contexts;
        _steam = steam;
        _games = games;
        _sessions = sessions;
        _host = host;
        _logs = logs;
        _settings = settings;
        _options = options;
        _time = time;
        _logger = logger;
    }

    /// <summary>Raised when a launch starts, its phase changes, or it ends.</summary>
    public event EventHandler<ActiveSession>? SessionChanged;

    /// <summary>Raised after a launch ended and its session (if any) was saved.</summary>
    public event EventHandler<SessionEndedEventArgs>? SessionEnded;

    public IReadOnlyList<ActiveSession> Active
    {
        get
        {
            lock (_gate)
            {
                return _active.Values.Select(t => t.Snapshot()).ToList();
            }
        }
    }

    public ActiveSession? GetActive(Guid gameId)
    {
        lock (_gate)
        {
            return _active.TryGetValue(gameId, out var tracked) ? tracked.Snapshot() : null;
        }
    }

    /// <summary>Builds the launch plan without starting anything (launch preview, FR-CFG-06).</summary>
    /// <exception cref="LaunchException">The game cannot be launched.</exception>
    /// <param name="debug">Debug launch: Wine/DXVK/VKD3D log in detail (<see cref="LaunchDiagnostics"/>).</param>
    public async Task<LaunchPlan> BuildPlanAsync(Game game, LaunchProfile profile, bool debug = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var context = _contexts is null || game.Kind == GameKind.Steam
            ? null
            : await _contexts.GetContextAsync(game, cancellationToken).ConfigureAwait(false);
        return LaunchPlanBuilder.Build(
            game,
            profile,
            _settings.Current.Launch,
            OperatingSystem.IsWindows(),
            File.Exists,
            Directory.Exists,
            context,
            _contexts is null ? null : _contexts.FindProgram,
            game.Kind == GameKind.Steam ? _steam?.GetLaunchCommand(game) : null,
            _settings.Current.LocaleEmulator.Path,
            debug);
    }

    /// <exception cref="LaunchException">The game cannot be launched; carries a user-facing message.</exception>
    /// <param name="debug">Debug launch (<see cref="LaunchDiagnostics"/>).</param>
    public async Task<ActiveSession> LaunchAsync(Guid gameId, Guid? profileId = null, bool debug = false, CancellationToken cancellationToken = default)
    {
        var game = await _games.GetAsync(gameId, cancellationToken).ConfigureAwait(false)
                   ?? throw new LaunchException(LaunchError.ExecutableNotFound, LocalizableText.Of("Launch.Error.GameNotFound"));
        var profile = (profileId is { } id ? game.LaunchProfiles.FirstOrDefault(p => p.Id == id) : null) ?? game.DefaultProfile
                      ?? throw new LaunchException(LaunchError.ExecutableNotFound, LocalizableText.Of("Launch.Error.NoProfile"));

        if (_contexts is not null)
        {
            try
            {
                await _contexts.PrepareAsync(game, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                throw new LaunchException(LaunchError.StartFailed, LocalizableText.Of("Launch.Error.StartFailed", ("detail", ex.Message)), ex.Message, ex);
            }
        }

        var built = await BuildPlanAsync(game, profile, debug, cancellationToken).ConfigureAwait(false);
        LaunchPlan plan;
        IReadOnlyList<LocalizableText> warnings;
        try
        {
            (plan, warnings) = LaunchPreparation.Prepare(built, _locales, _aliasRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LaunchException(LaunchError.StartFailed, LocalizableText.Of("Launch.Error.StartFailed", ("detail", ex.Message)), ex.Message, ex);
        }

        var sessionId = Guid.NewGuid();
        var now = _time.GetUtcNow();

        Tracked tracked;
        lock (_gate)
        {
            if (_active.ContainsKey(gameId))
            {
                throw new LaunchException(LaunchError.AlreadyRunning, LocalizableText.Of("Launch.Error.AlreadyRunning"));
            }

            var logPath = _logs.Create(plan, sessionId);
            tracked = new Tracked(gameId, sessionId, profile.Id, now, logPath, new SessionMonitor(_options, now, LaunchTimeout(plan)))
            {
                Title = game.Title,
                Plan = plan,
                Warnings = warnings,
            };
            _active[gameId] = tracked;
        }

        RaiseChanged(tracked);

        try
        {
            tracked.Process = await _host.StartAsync(new GameProcessStartInfo(plan, sessionId, tracked.LogPath), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LaunchLogStore.Append(tracked.LogPath, $"=== Failed to start: {ex} ===");
            LogStartFailed(ex, game.Title, tracked.LogPath);
            lock (_gate)
            {
                _active.Remove(gameId);
            }

            tracked.Monitor.Observe([], _time.GetUtcNow());
            RaiseChanged(tracked);
            SessionEnded?.Invoke(this, new SessionEndedEventArgs(gameId, null, MonitorEndReason.NeverStarted, null, tracked.LogPath));
            throw ex as LaunchException
                  ?? new LaunchException(LaunchError.StartFailed, LocalizableText.Of("Launch.Error.StartFailed", ("detail", ex.Message)), ex.Message, ex);
        }

        LaunchLogStore.Append(tracked.LogPath, $"[vintner] tracking: {tracked.Process.TrackingMethod}");
        LogLaunched(game.Title, plan.Debug ? "debug launch" : "launch", tracked.Process.TrackingMethod, tracked.LogPath);
        tracked.Loop = Task.Run(() => MonitorAsync(tracked, _shutdown.Token), CancellationToken.None);
        return tracked.Snapshot();
    }

    /// <summary>Asks the game to exit, killing it after the grace period (FR-RUN-03).</summary>
    public async Task StopAsync(Guid gameId)
    {
        Tracked? tracked;
        lock (_gate)
        {
            _active.TryGetValue(gameId, out tracked);
        }

        if (tracked?.Process is { } process)
        {
            LaunchLogStore.Append(tracked.LogPath, LaunchLogAnalyzer.StopRequested);
            await process.StopAsync(_options.StopGracePeriod).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles sessions left in the running state by a previous Vintner instance:
    /// re-attaches when the game is still running, otherwise closes them at the
    /// last heartbeat (FR-PT-02).
    /// </summary>
    public async Task RecoverAsync(CancellationToken cancellationToken = default)
    {
        var running = await _sessions.GetRunningAsync(cancellationToken).ConfigureAwait(false);
        foreach (var session in running)
        {
            IGameProcess? process = null;
            Game? game = null;
            try
            {
                game = await _games.GetAsync(session.GameId, cancellationToken).ConfigureAwait(false);
                process = await _host.TryReattachAsync(session.Id, session.TrackingMethod, game?.InstallDirectory, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogReattachFailed(ex, game?.Title ?? session.GameId.ToString("N"));
            }

            var now = _time.GetUtcNow();
            if (process is not null && ProcessClassifier.GameProcesses(process.Snapshot()).Any())
            {
                var paused = session.LastHeartbeatAt - session.StartedAt - TimeSpan.FromSeconds(session.DurationSeconds);
                var monitor = SessionMonitor.ForRunningSession(_options, session.StartedAt, paused < TimeSpan.Zero ? TimeSpan.Zero : paused, now);
                var logs = _logs.List(session.GameId);
                var logPath = logs.Count > 0 ? logs[0].Path : Path.Combine(_logs.DirectoryFor(session.GameId), "recovered.log");
                var tracked = new Tracked(session.GameId, session.Id, session.LaunchProfileId ?? Guid.Empty, session.StartedAt, logPath, monitor)
                {
                    Title = game?.Title,
                    Process = process,
                    Session = session,
                };

                lock (_gate)
                {
                    if (_active.ContainsKey(session.GameId))
                    {
                        continue;
                    }

                    _active[session.GameId] = tracked;
                }

                LaunchLogStore.Append(logPath, "[vintner] re-attached after restart");
                var reattached = game?.Title ?? session.GameId.ToString("N");
                LogReattached(reattached, logPath);
                RaiseChanged(tracked);
                tracked.Loop = Task.Run(() => MonitorAsync(tracked, _shutdown.Token), CancellationToken.None);
                continue;
            }

            if (process is not null)
            {
                await process.DisposeAsync().ConfigureAwait(false);
            }

            session.EndedAt = session.LastHeartbeatAt;
            session.State = SessionState.Recovered;
            await _sessions.CompleteAsync(session, cancellationToken).ConfigureAwait(false);
            var recovered = game?.Title ?? session.GameId.ToString("N");
            LogRecovered(recovered, session.DurationSeconds);
            SessionEnded?.Invoke(this, new SessionEndedEventArgs(session.GameId, session, MonitorEndReason.Exited, null, string.Empty));
        }
    }

    /// <summary>
    /// Stops monitoring without ending sessions: running games keep running, their progress is
    /// saved, and they are re-attached on next start. Called on quitting while the services
    /// still work (saving needs the database); disposing does it too, once.
    /// </summary>
    public async Task StopTrackingAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        await _shutdown.CancelAsync().ConfigureAwait(false);
        Task[] loops;
        lock (_gate)
        {
            loops = _active.Values.Select(t => t.Loop).OfType<Task>().ToArray();
        }

        try
        {
            await Task.WhenAll(loops).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Best effort on shutdown.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopTrackingAsync().ConfigureAwait(false);
        _shutdown.Dispose();
    }

    private async Task MonitorAsync(Tracked tracked, CancellationToken cancellationToken)
    {
        var process = tracked.Process!;
        var lastHeartbeat = _time.GetUtcNow();
        try
        {
            while (true)
            {
                var now = _time.GetUtcNow();
                IReadOnlyList<ProcessEntry> snapshot;
                try
                {
                    snapshot = process.Snapshot();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogSnapshotFailed(ex, tracked.Title ?? tracked.GameId.ToString("N"));
                    await Task.Delay(_options.PollInterval, _time, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var phaseChanged = tracked.Monitor.Observe(snapshot, now);
                if (phaseChanged && tracked.Monitor.Phase == MonitorPhase.Running && tracked.Session is null)
                {
                    tracked.Session = new PlaySession
                    {
                        Id = tracked.SessionId,
                        GameId = tracked.GameId,
                        LaunchProfileId = tracked.ProfileId == Guid.Empty ? null : tracked.ProfileId,
                        StartedAt = tracked.Monitor.StartedAt!.Value,
                        LastHeartbeatAt = now,
                        State = SessionState.Running,
                        Source = SessionSource.Tracked,
                        TrackingMethod = process.TrackingMethod,
                    };
                    await _sessions.AddAsync(tracked.Session, CancellationToken.None).ConfigureAwait(false);
                    lastHeartbeat = now;
                    LaunchLogStore.Append(tracked.LogPath, $"[vintner] game process detected: {Describe(tracked.Monitor.LastGameProcesses)}");
                }

                // The Ended notification is raised by FinishAsync once the session is persisted.
                if (phaseChanged && tracked.Monitor.Phase != MonitorPhase.Ended)
                {
                    RaiseChanged(tracked);
                }

                if (tracked.Monitor.Phase == MonitorPhase.Ended)
                {
                    break;
                }

                if (tracked.Session is not null && now - lastHeartbeat >= _options.HeartbeatInterval)
                {
                    tracked.Session.LastHeartbeatAt = now;
                    tracked.Session.DurationSeconds = (long)tracked.Monitor.PlayedDuration(now).TotalSeconds;
                    await _sessions.UpdateAsync(tracked.Session, CancellationToken.None).ConfigureAwait(false);
                    lastHeartbeat = now;
                }

                await Task.Delay(_options.PollInterval, _time, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Vintner is shutting down: persist progress, keep the session open for re-attach.
            if (tracked.Session is not null)
            {
                var now = _time.GetUtcNow();
                tracked.Session.LastHeartbeatAt = now;
                tracked.Session.DurationSeconds = (long)tracked.Monitor.PlayedDuration(now).TotalSeconds;
                await _sessions.UpdateAsync(tracked.Session, CancellationToken.None).ConfigureAwait(false);
            }

            await process.DisposeAsync().ConfigureAwait(false);
            return;
        }
        catch (Exception ex)
        {
            LogMonitorFailed(ex, tracked.Title ?? tracked.GameId.ToString("N"));
        }

        await FinishAsync(tracked).ConfigureAwait(false);
    }

    private async Task FinishAsync(Tracked tracked)
    {
        var process = tracked.Process!;
        var exitCode = process.ExitCode;
        var now = _time.GetUtcNow();
        if (tracked.Monitor.Phase != MonitorPhase.Ended)
        {
            tracked.Monitor.Observe([], now);
        }

        if (tracked.Session is { } session)
        {
            session.EndedAt = tracked.Monitor.EndedAt ?? now;
            session.DurationSeconds = (long)tracked.Monitor.PlayedDuration(session.EndedAt.Value).TotalSeconds;
            session.LastHeartbeatAt = now;
            session.ExitCode = exitCode;
            session.State = SessionState.Completed;
            await _sessions.CompleteAsync(session, CancellationToken.None).ConfigureAwait(false);
        }

        LaunchLogStore.Append(
            tracked.LogPath,
            $"=== Ended: reason={tracked.Monitor.EndReason}, exit code={DescribeExit(exitCode)}, ran for {now - tracked.LaunchedAt:hh\\:mm\\:ss}, played={tracked.Monitor.PlayedDuration(now):hh\\:mm\\:ss} ===");
        var findings = await Task.Run(() => Diagnose(tracked, exitCode, now - tracked.LaunchedAt)).ConfigureAwait(false);
        var title = tracked.Title ?? tracked.GameId.ToString("N");
        var played = TimeSpan.FromSeconds(tracked.Session?.DurationSeconds ?? 0).ToString(@"hh\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        if (findings.Any(f => f.IsProblem))
        {
            var summary = string.Join("; ", findings.Select(f => f.Summary));
            LogEndedWithProblems(title, tracked.Monitor.EndReason, summary, tracked.LogPath);
        }
        else
        {
            LogEnded(title, tracked.Monitor.EndReason, played);
        }

        lock (_gate)
        {
            _active.Remove(tracked.GameId);
        }

        await process.DisposeAsync().ConfigureAwait(false);
        _logs.Prune(tracked.GameId);
        RaiseChanged(tracked);
        SessionEnded?.Invoke(this, new SessionEndedEventArgs(tracked.GameId, tracked.Session, tracked.Monitor.EndReason, exitCode, tracked.LogPath)
        {
            Findings = findings,
        });
    }

    private static string DescribeExit(int? exitCode) => exitCode switch
    {
        null => "unknown",
        > 128 and <= 128 + 31 => $"{exitCode} (killed by {LaunchLogAnalyzer.SignalName(exitCode.Value - 128)})",
        _ => exitCode.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// Appends the game's own log files and the diagnosis to the launch log
    /// (docs/modules/05-launch-and-tracking.md §7). Never throws: logging must not break a session.
    /// </summary>
    private IReadOnlyList<LaunchFinding> Diagnose(Tracked tracked, int? exitCode, TimeSpan ranFor)
    {
        try
        {
            if (tracked.Plan is { SteamAppId: null } plan)
            {
                var files = GameLogFiles.Find(GameLogFiles.Roots(plan), tracked.LaunchedAt.UtcDateTime.AddSeconds(-2), tracked.LogPath);
                if (files.Count > 0)
                {
                    LaunchLogStore.Append(tracked.LogPath, GameLogFiles.Format(files));
                }
            }

            var findings = LaunchLogAnalyzer.Analyze(LaunchLogStore.ReadForAnalysis(tracked.LogPath), exitCode, ranFor);
            LaunchLogStore.Append(tracked.LogPath, LaunchLogAnalyzer.Format(findings));
            return findings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogDiagnoseFailed(ex, tracked.LogPath);
            return [];
        }
    }

    private TimeSpan? LaunchTimeout(LaunchPlan plan) =>
        plan.SteamAppId is not null ? _options.SteamLaunchTimeout
        : plan.UsesRunner ? _options.RunnerLaunchTimeout
        : null;

    private void RaiseChanged(Tracked tracked) => SessionChanged?.Invoke(this, tracked.Snapshot());

    private static string Describe(IReadOnlyList<ProcessEntry> processes) =>
        string.Join(", ", processes.Take(5).Select(p => $"{p.Name} ({p.Pid})"));

    private sealed class Tracked(Guid gameId, Guid sessionId, Guid profileId, DateTimeOffset launchedAt, string logPath, SessionMonitor monitor)
    {
        public Guid GameId { get; } = gameId;

        /// <summary>Null for sessions re-attached after a restart.</summary>
        public string? Title { get; init; }

        public LaunchPlan? Plan { get; init; }

        /// <summary>Problems found before the start (<see cref="LaunchPreparation"/>), shown to the user.</summary>
        public IReadOnlyList<LocalizableText> Warnings { get; init; } = [];

        public Guid SessionId { get; } = sessionId;

        public Guid ProfileId { get; } = profileId;

        public DateTimeOffset LaunchedAt { get; } = launchedAt;

        public string LogPath { get; } = logPath;

        public SessionMonitor Monitor { get; } = monitor;

        public IGameProcess? Process { get; set; }

        public PlaySession? Session { get; set; }

        public Task? Loop { get; set; }

        public ActiveSession Snapshot() =>
            new(GameId, SessionId, ProfileId, Monitor.Phase, LaunchedAt, Monitor.StartedAt, Monitor.PausedDuration, LogPath)
            {
                Warnings = Warnings,
            };
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 started ({Kind}, tracking: {Method}); launch log {LogPath}")]
    private partial void LogLaunched(string title, string kind, string method, string logPath);

    [LoggerMessage(Level = LogLevel.Error, Message = "「{Title}」 could not be started; launch log {LogPath}")]
    private partial void LogStartFailed(Exception exception, string title, string logPath);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 ended ({Reason}), played {Played}")]
    private partial void LogEnded(string title, MonitorEndReason reason, string played);

    [LoggerMessage(Level = LogLevel.Warning, Message = "「{Title}」 ended ({Reason}) with problems: {Findings}; launch log {LogPath}")]
    private partial void LogEndedWithProblems(string title, MonitorEndReason reason, string findings, string logPath);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not analyse the launch log {LogPath}")]
    private partial void LogDiagnoseFailed(Exception exception, string logPath);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the processes of 「{Title}」 failed")]
    private partial void LogSnapshotFailed(Exception exception, string title);

    [LoggerMessage(Level = LogLevel.Error, Message = "Tracking 「{Title}」 failed")]
    private partial void LogMonitorFailed(Exception exception, string title);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 is still running from the previous run of Vintner; tracking it again (launch log {LogPath})")]
    private partial void LogReattached(string title, string logPath);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Re-attaching to 「{Title}」 failed")]
    private partial void LogReattachFailed(Exception exception, string title);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 was running when Vintner last exited; its session was closed at the last heartbeat ({Seconds}s played)")]
    private partial void LogRecovered(string title, long seconds);
}
