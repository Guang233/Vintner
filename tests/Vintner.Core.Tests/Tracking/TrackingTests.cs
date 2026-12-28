using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Tracking;

namespace Vintner.Core.Tests.Tracking;

public class ProcessClassifierTests
{
    [Theory]
    [InlineData("wineserver", null, true)]
    [InlineData("C:\\windows\\system32\\services.exe", null, true)]
    [InlineData("Z:\\games\\Game.exe", null, false)]
    [InlineData("python3", "/usr/bin/python3 /usr/bin/umu-run game.exe", true)]
    [InlineData("python3", "/opt/renpy/lib/python3 game.py", false)]
    [InlineData("python3", "python3 /home/u/.steam/root/compatibilitytools.d/GE-Proton10-34/proton waitforexitandrun /games/vn/game.exe", true)]
    [InlineData("python3", "python3 /games/proton/run.py", false)]
    [InlineData("gamescope", null, true)]
    [InlineData("sh", "sh -c \"$@\"; code=$?; \"$0\" -w; exit $code /usr/bin/wineserver /usr/bin/wine /games/game.exe", true)]
    [InlineData("sh", "/bin/sh /games/native/start.sh", false)]
    [InlineData("LEProc.exe", null, true)]
    public void Classifies_infrastructure(string name, string? commandLine, bool expected)
    {
        Assert.Equal(expected, ProcessClassifier.IsInfrastructure(new ProcessEntry(1, ProcessClassifier.NormalizeName(name), commandLine)));
    }
}

public class SessionMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProcessEntry Game = new(10, "Game.exe");
    private static readonly ProcessEntry Launcher = new(9, "Launcher.exe");
    private static readonly ProcessEntry WineServer = new(5, "wineserver");

    private static SessionMonitor Create() => new(new TrackingOptions(), T0);

    [Fact]
    public void Starts_on_first_game_process_and_ends_after_debounce()
    {
        // Large jumps between samples below would otherwise count as system suspend.
        var monitor = new SessionMonitor(new TrackingOptions { SuspendThreshold = TimeSpan.FromDays(1) }, T0);

        Assert.False(monitor.Observe([WineServer], T0));
        Assert.Equal(MonitorPhase.Launching, monitor.Phase);
        Assert.True(monitor.Observe([WineServer, Game], T0.AddSeconds(2)));
        Assert.Equal(MonitorPhase.Running, monitor.Phase);
        Assert.Equal(T0.AddSeconds(2), monitor.StartedAt);

        monitor.Observe([WineServer, Game], T0.AddMinutes(10));
        Assert.False(monitor.Observe([WineServer], T0.AddMinutes(10).AddSeconds(2)));
        Assert.True(monitor.Observe([WineServer], T0.AddMinutes(10).AddSeconds(6)));

        Assert.Equal(MonitorPhase.Ended, monitor.Phase);
        Assert.Equal(MonitorEndReason.Exited, monitor.EndReason);
        Assert.Equal(T0.AddMinutes(10), monitor.EndedAt);
        Assert.Equal(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(2), monitor.PlayedDuration(T0.AddHours(1)));
    }

    [Fact]
    public void Launcher_handing_over_to_game_within_debounce_keeps_session()
    {
        var monitor = Create();
        monitor.Observe([Launcher], T0);
        monitor.Observe([WineServer], T0.AddSeconds(2)); // launcher gone, game not yet visible
        monitor.Observe([WineServer, Game], T0.AddSeconds(4));

        Assert.Equal(MonitorPhase.Running, monitor.Phase);
        Assert.Equal(T0, monitor.StartedAt);
    }

    [Fact]
    public void Ends_immediately_when_everything_exited()
    {
        var monitor = Create();
        monitor.Observe([Game], T0);

        // The game exited somewhere within the last poll interval; it is counted up to now.
        Assert.True(monitor.Observe([], T0.AddSeconds(2)));
        Assert.Equal(T0.AddSeconds(2), monitor.EndedAt);
    }

    [Fact]
    public void Never_started_when_process_exits_without_game_or_times_out()
    {
        var exited = Create();
        exited.Observe([], T0.AddSeconds(1));

        var timedOut = Create();
        timedOut.Observe([WineServer], T0.AddSeconds(1));
        timedOut.Observe([WineServer], T0.AddSeconds(91));

        Assert.Equal(MonitorEndReason.NeverStarted, exited.EndReason);
        Assert.Equal(MonitorEndReason.NeverStarted, timedOut.EndReason);
        Assert.Equal(TimeSpan.Zero, timedOut.PlayedDuration(T0.AddHours(1)));
    }

    [Fact]
    public void Suspend_gap_is_not_counted()
    {
        var monitor = Create();
        monitor.Observe([Game], T0);
        monitor.Observe([Game], T0.AddSeconds(2));
        monitor.Observe([Game], T0.AddHours(8)); // laptop slept overnight
        monitor.Observe([Game], T0.AddHours(8).AddSeconds(2));
        monitor.Observe([], T0.AddHours(8).AddSeconds(4));

        // Played: 2s before sleep + 2s poll interval credited + 2s after + final 2s poll interval.
        Assert.Equal(TimeSpan.FromSeconds(8), monitor.PlayedDuration(T0.AddDays(1)));
    }
}

public sealed class GameSessionServiceTests : IAsyncDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vintner-sessions-" + Guid.NewGuid().ToString("N"));
    private readonly CountingTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero));
    private int _observedTimers;
    private readonly InMemoryGames _games = new();
    private readonly InMemorySessions _sessions;
    private readonly FakeHost _host = new();
    private readonly GameSessionService _service;
    private readonly Game _game;

    public GameSessionServiceTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "game.sh"), "#!/bin/sh");
        _sessions = new InMemorySessions(_games);
        _game = new Game { Title = "Test", Kind = GameKind.Native, InstallDirectory = _dir };
        _game.LaunchProfiles.Add(new LaunchProfile { GameId = _game.Id, Executable = "game.sh", IsDefault = true });
        _games.Items[_game.Id] = _game;

        var settings = Substitute.For<ISettingsService>();
        settings.Current.Returns(new AppSettings());
        var paths = new AppPaths(_dir, _dir, _dir, _dir);
        _service = new GameSessionService(
            _games, _sessions, _host, new LaunchLogStore(paths, _time), settings, new TrackingOptions(), _time,
            NullLogger<GameSessionService>.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException();
            }

            await Task.Delay(10);
        }
    }

    /// <summary>Advances fake time in poll-sized steps so the monitor loop observes every step.</summary>
    private async Task Advance(TimeSpan total)
    {
        var step = TimeSpan.FromSeconds(2);
        for (var elapsed = TimeSpan.Zero; elapsed < total; elapsed += step)
        {
            // Wait until the monitor loop scheduled its next delay, then let it fire.
            await Until(() => _time.TimersCreated > _observedTimers);
            _observedTimers = _time.TimersCreated;
            _time.Advance(step);
        }
    }

    [Fact]
    public async Task Records_a_complete_session()
    {
        _host.Processes = [new ProcessEntry(1, "game.sh")];
        SessionEndedEventArgs? ended = null;
        _service.SessionEnded += (_, e) => ended = e;

        await _service.LaunchAsync(_game.Id, cancellationToken: TestContext.Current.CancellationToken);
        await Until(() => _sessions.Items.Count == 1);
        Assert.Equal(MonitorPhase.Running, _service.GetActive(_game.Id)?.Phase);

        await Advance(TimeSpan.FromMinutes(2));
        await Until(() => _sessions.Updates > 0); // heartbeat persisted

        _host.Processes = [];
        await Advance(TimeSpan.FromSeconds(2));
        await Until(() => ended is not null);

        var session = Assert.Single(_sessions.Items.Values);
        Assert.Equal(SessionState.Completed, session.State);
        Assert.InRange(session.DurationSeconds, 118, 122);
        Assert.Equal(session.DurationSeconds, _game.PlaytimeSeconds);
        Assert.Equal(session.EndedAt, _game.LastPlayedAt);
        Assert.Equal(PlayStatus.Playing, _game.Status);
        Assert.Null(_service.GetActive(_game.Id));
        Assert.Contains("=== Ended", await File.ReadAllTextAsync(ended!.LogPath, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Crash_is_diagnosed_with_the_games_own_log()
    {
        _host.Processes = [new ProcessEntry(1, "game.sh")];
        _host.Output = "wine: Unhandled page fault on read access to 00000000 at address 0040123A (thread 0024), starting debugger...";
        _host.ExitCode = 128 + 11;
        SessionEndedEventArgs? ended = null;
        _service.SessionEnded += (_, e) => ended = e;

        await _service.LaunchAsync(_game.Id, cancellationToken: TestContext.Current.CancellationToken);
        await Until(() => _sessions.Items.Count == 1);
        await File.WriteAllTextAsync(Path.Combine(_dir, "traceback.txt"), """
            I'm sorry, but an uncaught exception occurred.

            Full traceback:
              File "game/script.rpy", line 12, in script
            NameError: name 'heroine' is not defined
            """, TestContext.Current.CancellationToken);
        _host.Processes = [];
        await Advance(TimeSpan.FromSeconds(2));
        await Until(() => ended is not null);

        Assert.Equal(
            [LaunchFindingKind.Signal, LaunchFindingKind.WineCrash, LaunchFindingKind.PythonError, LaunchFindingKind.GameLogFile],
            ended!.Findings.Select(f => f.Kind));
        Assert.Equal("NameError: name 'heroine' is not defined", ended.Findings[2].Message.Arguments!["error"]);
        var log = await File.ReadAllTextAsync(ended.LogPath, TestContext.Current.CancellationToken);
        Assert.Contains("exit code=139 (killed by SIGSEGV, segmentation fault)", log, StringComparison.Ordinal);
        Assert.Contains(LaunchLogAnalyzer.GameFilesHeader, log, StringComparison.Ordinal);
        Assert.Contains("- crash in Wine: page fault on read access to 00000000 at address 0040123A", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Second_launch_of_running_game_is_rejected()
    {
        _host.Processes = [new ProcessEntry(1, "game.sh")];
        await _service.LaunchAsync(_game.Id, cancellationToken: TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<LaunchException>(() => _service.LaunchAsync(_game.Id, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(LaunchError.AlreadyRunning, ex.Error);
    }

    [Fact]
    public async Task Process_that_never_shows_a_game_creates_no_session()
    {
        _host.Processes = [];
        SessionEndedEventArgs? ended = null;
        _service.SessionEnded += (_, e) => ended = e;

        await _service.LaunchAsync(_game.Id, cancellationToken: TestContext.Current.CancellationToken);
        await Until(() => ended is not null);

        Assert.Equal(MonitorEndReason.NeverStarted, ended!.Reason);
        Assert.Empty(_sessions.Items);
    }

    [Fact]
    public async Task Start_failure_is_reported_as_launch_exception()
    {
        _host.FailWith = new InvalidOperationException("no such file");

        var ex = await Assert.ThrowsAsync<LaunchException>(() => _service.LaunchAsync(_game.Id, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(LaunchError.StartFailed, ex.Error);
        Assert.Null(_service.GetActive(_game.Id));
    }

    [Fact]
    public async Task Recovery_closes_orphaned_sessions_at_last_heartbeat()
    {
        var start = _time.GetUtcNow().AddHours(-3);
        var orphan = new PlaySession
        {
            GameId = _game.Id,
            StartedAt = start,
            LastHeartbeatAt = start.AddMinutes(30),
            DurationSeconds = 1800,
            State = SessionState.Running,
            TrackingMethod = "cgroup",
        };
        _sessions.Items[orphan.Id] = orphan;

        await _service.RecoverAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Recovered, orphan.State);
        Assert.Equal(start.AddMinutes(30), orphan.EndedAt);
        Assert.Equal(1800, _game.PlaytimeSeconds);
    }

    [Fact]
    public async Task Recovery_reattaches_running_games()
    {
        var start = _time.GetUtcNow().AddMinutes(-10);
        var running = new PlaySession
        {
            GameId = _game.Id,
            StartedAt = start,
            LastHeartbeatAt = start.AddMinutes(9),
            DurationSeconds = 540,
            State = SessionState.Running,
            TrackingMethod = "cgroup",
        };
        _sessions.Items[running.Id] = running;
        _host.Processes = [new ProcessEntry(1, "Game.exe")];
        _host.Reattachable = true;

        await _service.RecoverAsync(TestContext.Current.CancellationToken);

        var active = _service.GetActive(_game.Id);
        Assert.NotNull(active);
        Assert.Equal(MonitorPhase.Running, active.Phase);
        Assert.Equal(start, active.StartedAt);
        Assert.Equal(SessionState.Running, running.State);
    }

    private sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private int _timers;

        public int TimersCreated => Volatile.Read(ref _timers);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref _timers);
            return timer;
        }
    }

    private sealed class FakeHost : IGameProcessHost
    {
        public IReadOnlyList<ProcessEntry> Processes { get; set; } = [];

        public Exception? FailWith { get; set; }

        public bool Reattachable { get; set; }

        /// <summary>What the "game" prints (appended to the launch log, like the real hosts do).</summary>
        public string? Output { get; set; }

        public int ExitCode { get; set; }

        public Task<IGameProcess> StartAsync(GameProcessStartInfo startInfo, CancellationToken cancellationToken = default)
        {
            if (FailWith is { } ex)
            {
                return Task.FromException<IGameProcess>(ex);
            }

            if (Output is { } output)
            {
                LaunchLogStore.Append(startInfo.LogFilePath, output);
            }

            return Task.FromResult<IGameProcess>(new FakeProcess(this, startInfo.SessionId));
        }

        public Task<IGameProcess?> TryReattachAsync(Guid sessionId, string? trackingMethod, string? installDirectory, CancellationToken cancellationToken = default) =>
            Task.FromResult<IGameProcess?>(Reattachable ? new FakeProcess(this, sessionId) : null);
    }

    private sealed class FakeProcess(FakeHost host, Guid sessionId) : IGameProcess
    {
        public Guid SessionId => sessionId;

        public string TrackingMethod => "fake";

        public int? ExitCode => host.Processes.Count == 0 ? host.ExitCode : null;

        public IReadOnlyList<ProcessEntry> Snapshot() => host.Processes;

        public Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
        {
            host.Processes = [];
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class InMemoryGames : IGameRepository
    {
        public Dictionary<Guid, Game> Items { get; } = [];

        public Task<IReadOnlyList<Game>> GetAllAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Game>>(Items.Values.ToList());

        public Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(Items.GetValueOrDefault(id));

        public Task AddAsync(Game game, CancellationToken cancellationToken = default)
        {
            Items[game.Id] = game;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(Game game, CancellationToken cancellationToken = default) => AddAsync(game, cancellationToken);

        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
        {
            Items.Remove(id);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Game>> FindByExecutableAsync(string executablePath, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Game>>([]);
    }

    private sealed class InMemorySessions(InMemoryGames games) : IPlaySessionRepository
    {
        public Dictionary<Guid, PlaySession> Items { get; } = [];

        public int Updates { get; private set; }

        public Task AddAsync(PlaySession session, CancellationToken cancellationToken = default)
        {
            Items[session.Id] = session;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(PlaySession session, CancellationToken cancellationToken = default)
        {
            Items[session.Id] = session;
            Updates++;
            return Task.CompletedTask;
        }

        public Task CompleteAsync(PlaySession session, CancellationToken cancellationToken = default)
        {
            Items[session.Id] = session;
            if (games.Items.TryGetValue(session.GameId, out var game))
            {
                game.PlaytimeSeconds += session.DurationSeconds;
                game.LastPlayedAt = session.EndedAt;
                if (game.Status == PlayStatus.NotStarted)
                {
                    game.Status = PlayStatus.Playing;
                }
            }

            return Task.CompletedTask;
        }

        public Task ReviseAsync(PlaySession session, CancellationToken cancellationToken = default) => AddAsync(session, cancellationToken);

        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
        {
            Items.Remove(id);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<PlaySession>> GetForGameAsync(Guid gameId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PlaySession>>(Items.Values.Where(s => s.GameId == gameId).ToList());

        public Task<IReadOnlyList<PlaySession>> GetRunningAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PlaySession>>(Items.Values.Where(s => s.State == SessionState.Running).ToList());

        public Task<IReadOnlyList<PlaySession>> GetFinishedAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PlaySession>>(Items.Values.Where(s => s.State != SessionState.Running).ToList());
    }
}
