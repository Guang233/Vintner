using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Vintner.Core;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Infrastructure.Persistence;
using Vintner.Tests.Common;

namespace Vintner.Infrastructure.Tests.Steam;

/// <summary>Import, sync and play time against a fake Steam tree and a real database.</summary>
public sealed class SteamServiceTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly FakeTimeProvider _time = new(T0);
    private FakeSteam _steam = null!;
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SteamService Steam => _services.GetRequiredService<SteamService>();

    private LibraryService Library => _services.GetRequiredService<LibraryService>();

    public async ValueTask InitializeAsync()
    {
        _steam = new FakeSteam(Path.Combine(_temp.Path, "Steam"));
        _steam.AddAccount(42, "me");
        _steam.WriteAppInfo(
        [
            (504230, "Game", "Celeste", null),
            (365670, "Application", "Blender", null),
            (1493710, "Tool", "Proton Experimental", null),
        ]);
        _steam.AddApp(504230, "Celeste");
        _steam.AddApp(365670, "Blender");
        _steam.AddApp(1493710, "Proton Experimental");
        _steam.AddArtwork("504230/abc/library_600x900.jpg");
        _steam.AddArtwork("504230/library_hero.jpg");

        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<TimeProvider>(_time);
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.RemoveAll<IMetadataProvider>();
        services.RemoveAll<IArtworkProvider>();
        services.AddSingleton(new SteamEnvironment([_steam.Root], IsWindows: false, _ => "/usr/bin/steam"));
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
        await _services.GetRequiredService<ISettingsService>().LoadAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private async Task<Game> ImportCelesteAsync()
    {
        var scan = await Steam.ScanAsync(Ct);
        return Assert.Single(await Steam.ImportAsync(scan.Apps.Where(a => a.Category == SteamAppCategory.Game), Ct));
    }

    [Fact]
    public async Task Scan_hides_tools_and_marks_other_apps()
    {
        var scan = await Steam.ScanAsync(Ct);

        Assert.Equal(_steam.Root, Assert.Single(scan.Installs).Root);
        Assert.Equal(42, Assert.Single(scan.Accounts).AccountId);
        Assert.Equal(["Blender", "Celeste"], scan.Apps.Select(a => a.Title));
        Assert.Equal(SteamAppCategory.Other, scan.Apps[0].Category);
        Assert.Equal(SteamAppCategory.Game, scan.Apps[1].Category);
    }

    [Fact]
    public async Task Import_creates_steam_games_with_local_artwork_once()
    {
        var game = await ImportCelesteAsync();

        var stored = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Equal(GameKind.Steam, stored.Kind);
        Assert.Equal(504230, stored.SteamAppId);
        Assert.True(stored.IsInstalled);
        Assert.EndsWith(Path.Combine("steamapps", "common", "Celeste"), stored.InstallDirectory, StringComparison.Ordinal);
        Assert.Equal("SteamLocal", stored.Cover!.Source);
        Assert.True(File.Exists(stored.Cover.LocalPath));
        Assert.StartsWith(_temp.Paths.DataDirectory, stored.Cover.LocalPath, StringComparison.Ordinal);
        Assert.NotNull(stored.Hero);
        Assert.False(stored.IsLocked(MetadataFields.Cover));
        Assert.Equal(["/usr/bin/steam", "steam://rungameid/504230"], Steam.GetLaunchCommand(stored));

        var scan = await Steam.ScanAsync(Ct);
        var again = await Steam.ImportAsync(scan.Apps, Ct);
        Assert.DoesNotContain(again, g => g.SteamAppId == 504230);
    }

    [Fact]
    public async Task Sync_tracks_uninstall_and_reinstall_and_auto_imports_when_enabled()
    {
        var game = await ImportCelesteAsync();

        _steam.RemoveApp(504230);
        var removed = await Steam.SyncAsync(Ct);
        Assert.Equal(1, removed.Uninstalled);
        Assert.False((await Library.GetAsync(game.Id, Ct))!.IsInstalled);

        _steam.AddApp(504230, "Celeste");
        _steam.AddApp(413150, "Stardew Valley");
        var restored = await Steam.SyncAsync(Ct);
        Assert.Equal(1, restored.Restored);
        Assert.Equal(1, restored.NewAvailable);
        Assert.True((await Library.GetAsync(game.Id, Ct))!.IsInstalled);

        await _services.GetRequiredService<ISettingsService>().UpdateAsync(s => s with { Steam = s.Steam with { AutoImportNew = true } }, Ct);
        var imported = await Steam.SyncAsync(Ct);
        Assert.Equal(1, imported.Imported);
        Assert.Contains(await Library.GetAllAsync(Ct), g => g.SteamAppId == 413150);
    }

    [Fact]
    public async Task Steam_play_time_is_recorded_and_missing_time_estimated()
    {
        _steam.SetPlaytime(42, 504230, 300, T0.AddDays(-30));
        var game = await ImportCelesteAsync();

        var baseline = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Equal(300, baseline.SteamPlaytimeMinutes);
        Assert.Equal(T0.AddDays(-30), baseline.SteamLastPlayedAt);
        Assert.Equal(PlayStatus.Playing, baseline.Status);
        Assert.Empty(await _services.GetRequiredService<IPlaySessionRepository>().GetForGameAsync(game.Id, Ct));

        // Played 90 minutes from the Steam client; Vintner tracked 30 of them.
        await _services.GetRequiredService<IPlaySessionRepository>().CompleteAsync(new PlaySession
        {
            GameId = game.Id,
            StartedAt = T0.AddHours(1),
            EndedAt = T0.AddHours(1.5),
            LastHeartbeatAt = T0.AddHours(1.5),
            DurationSeconds = 1800,
            State = SessionState.Completed,
        }, Ct);
        _time.Advance(TimeSpan.FromDays(1));
        _steam.SetPlaytime(42, 504230, 390, T0.AddHours(20));

        Assert.Equal(1, await Steam.CapturePlaytimeAsync(Ct));
        Assert.Equal(0, await Steam.CapturePlaytimeAsync(Ct)); // unchanged

        var after = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Equal(390, after.SteamPlaytimeMinutes);
        Assert.Equal(1800, after.PlaytimeSeconds); // estimated sessions do not count as Vintner time
        var sessions = await _services.GetRequiredService<IPlaySessionRepository>().GetForGameAsync(game.Id, Ct);
        var estimate = Assert.Single(sessions, s => s.Source == SessionSource.SteamDelta);
        Assert.Equal(3600, estimate.DurationSeconds);
        Assert.Equal(T0.AddHours(20), estimate.EndedAt);
    }

    [Fact]
    public async Task Remove_all_only_removes_steam_games()
    {
        await ImportCelesteAsync();
        await Library.AddAsync(new Game { Kind = GameKind.Native, Title = "Other", InstallDirectory = "/games/other" }, Ct);

        Assert.Equal(1, await Steam.RemoveAllAsync(Ct));

        Assert.Equal("Other", Assert.Single(await Library.GetAllAsync(Ct)).Title);
    }
}
