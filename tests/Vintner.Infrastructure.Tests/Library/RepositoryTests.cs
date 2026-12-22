using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Platform;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Tests.Library;

public sealed class RepositoryTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private ServiceProvider _services = null!;

    private IGameRepository Games => _services.GetRequiredService<IGameRepository>();

    private IPlaySessionRepository Sessions => _services.GetRequiredService<IPlaySessionRepository>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerInfrastructure();
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private static Game NewGame(string title = "Game")
    {
        var game = new Game
        {
            Title = title,
            Kind = GameKind.Native,
            InstallDirectory = "/games/" + title,
            AddedAt = DateTimeOffset.UtcNow,
            Settings = new LaunchSettings { Environment = new() { ["A"] = "1", ["REMOVED"] = null }, CommandTemplate = "x %command%" },
        };
        game.LaunchProfiles.Add(new LaunchProfile { GameId = game.Id, Executable = "game", IsDefault = true });
        game.LaunchProfiles.Add(new LaunchProfile { GameId = game.Id, Executable = "config", SortOrder = 1, Name = "Config" });
        return game;
    }

    [Fact]
    public async Task Round_trips_game_with_profiles_and_settings()
    {
        var game = NewGame();
        await Games.AddAsync(game, Ct);

        var loaded = await Games.GetAsync(game.Id, Ct);

        Assert.NotNull(loaded);
        Assert.Equal("Game", loaded.Title);
        Assert.Equal(2, loaded.LaunchProfiles.Count);
        Assert.Equal(game.Settings, loaded.Settings);
        Assert.Null(loaded.Settings.Environment!["REMOVED"]);
        Assert.Equal(game.AddedAt.ToUnixTimeMilliseconds(), loaded.AddedAt.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Update_replaces_profiles_but_keeps_play_time()
    {
        var game = NewGame();
        await Games.AddAsync(game, Ct);
        await Sessions.CompleteAsync(Session(game.Id, 600), Ct);

        var stale = (await Games.GetAsync(game.Id, Ct))!;
        stale.PlaytimeSeconds = 0; // stale copy must not reset play time
        stale.Title = "Renamed";
        stale.IsFavorite = true;
        stale.LaunchProfiles.RemoveAll(p => p.Name == "Config");
        stale.LaunchProfiles[0].Arguments = "-fullscreen";
        stale.LaunchProfiles.Add(new LaunchProfile { Executable = "tool", Name = "Tool", SortOrder = 2 });
        await Games.UpdateAsync(stale, Ct);

        var loaded = (await Games.GetAsync(game.Id, Ct))!;
        Assert.Equal("Renamed", loaded.Title);
        Assert.True(loaded.IsFavorite);
        Assert.Equal(600, loaded.PlaytimeSeconds);
        Assert.Equal([string.Empty, "Tool"], loaded.LaunchProfiles.Select(p => p.Name).Order());
        Assert.Equal("-fullscreen", loaded.LaunchProfiles.Single(p => p.IsDefault).Arguments);
    }

    [Fact]
    public async Task Complete_adds_play_time_updates_last_played_and_status()
    {
        var game = NewGame();
        await Games.AddAsync(game, Ct);
        var running = Session(game.Id, 0, SessionState.Running);
        await Sessions.AddAsync(running, Ct);
        Assert.Single(await Sessions.GetRunningAsync(Ct));

        running.DurationSeconds = 1200;
        running.EndedAt = running.StartedAt.AddSeconds(1200);
        running.State = SessionState.Completed;
        await Sessions.CompleteAsync(running, Ct);
        await Sessions.CompleteAsync(Session(game.Id, 300, startedAt: running.StartedAt.AddDays(-1)), Ct);

        var loaded = (await Games.GetAsync(game.Id, Ct))!;
        Assert.Equal(1500, loaded.PlaytimeSeconds);
        Assert.Equal(running.EndedAt!.Value.ToUnixTimeMilliseconds(), loaded.LastPlayedAt!.Value.ToUnixTimeMilliseconds());
        Assert.Equal(PlayStatus.Playing, loaded.Status);
        Assert.Empty(await Sessions.GetRunningAsync(Ct));

        var sessions = await Sessions.GetForGameAsync(game.Id, Ct);
        Assert.Equal(2, sessions.Count);
        Assert.True(sessions[0].StartedAt > sessions[1].StartedAt);
    }

    [Fact]
    public async Task Sessions_revised_by_hand_correct_the_total_and_last_played()
    {
        var game = NewGame();
        await Games.AddAsync(game, Ct);
        var early = Session(game.Id, 600, startedAt: DateTimeOffset.UtcNow.AddDays(-9));
        var late = Session(game.Id, 100, startedAt: DateTimeOffset.UtcNow.AddDays(-2));
        await Sessions.CompleteAsync(early, Ct);
        await Sessions.CompleteAsync(late, Ct);

        // The game was left running: 100 s became 30 s.
        late.DurationSeconds = 30;
        late.EndedAt = late.StartedAt.AddSeconds(30);
        await Sessions.ReviseAsync(late, Ct);
        Assert.Equal(630, (await Games.GetAsync(game.Id, Ct))!.PlaytimeSeconds);

        var added = Session(game.Id, 7200, startedAt: DateTimeOffset.UtcNow.AddDays(-20));
        added.Source = SessionSource.Manual;
        await Sessions.ReviseAsync(added, Ct);
        Assert.Equal(7830, (await Games.GetAsync(game.Id, Ct))!.PlaytimeSeconds);

        await Sessions.DeleteAsync(late.Id, Ct);
        var loaded = (await Games.GetAsync(game.Id, Ct))!;
        Assert.Equal(7800, loaded.PlaytimeSeconds);
        Assert.Equal(early.EndedAt!.Value.ToUnixTimeMilliseconds(), loaded.LastPlayedAt!.Value.ToUnixTimeMilliseconds());

        await Sessions.DeleteAsync(early.Id, Ct);
        await Sessions.DeleteAsync(added.Id, Ct);
        loaded = (await Games.GetAsync(game.Id, Ct))!;
        Assert.Equal(0, loaded.PlaytimeSeconds);
        Assert.Null(loaded.LastPlayedAt);
    }

    [Fact]
    public async Task Delete_cascades_profiles_and_sessions()
    {
        var game = NewGame();
        await Games.AddAsync(game, Ct);
        await Sessions.CompleteAsync(Session(game.Id, 60), Ct);

        await Games.DeleteAsync(game.Id, Ct);

        Assert.Null(await Games.GetAsync(game.Id, Ct));
        Assert.Empty(await Sessions.GetForGameAsync(game.Id, Ct));
    }

    [Fact]
    public async Task Finds_games_by_resolved_executable_path()
    {
        var game = NewGame("Findable");
        await Games.AddAsync(game, Ct);

        var found = await Games.FindByExecutableAsync(Path.GetFullPath("/games/Findable/config"), Ct);

        Assert.Equal(game.Id, Assert.Single(found).Id);
    }

    private static PlaySession Session(Guid gameId, long seconds, SessionState state = SessionState.Completed, DateTimeOffset? startedAt = null)
    {
        var start = startedAt ?? DateTimeOffset.UtcNow.AddHours(-1);
        return new PlaySession
        {
            GameId = gameId,
            StartedAt = start,
            EndedAt = state == SessionState.Running ? null : start.AddSeconds(seconds),
            LastHeartbeatAt = start.AddSeconds(seconds),
            DurationSeconds = seconds,
            State = state,
        };
    }
}
