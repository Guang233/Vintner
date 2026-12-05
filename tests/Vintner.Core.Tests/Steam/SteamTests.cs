using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Steam;
using Vintner.Tests.Common;

namespace Vintner.Core.Tests.Steam;

public sealed class SteamFilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vintner-steam-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Reads_libraries_manifests_and_accounts()
    {
        var steam = new FakeSteam(Path.Combine(_dir, "Steam"));
        var library = steam.AddLibrary(Path.Combine(_dir, "Library 2"));
        steam.AddApp(413150, "Stardew Valley");
        steam.AddApp(1567800, "星空列车与白的旅行", library, stateFlags: 1026);
        steam.AddAccount(12345, "玩家");

        var folders = SteamLocator.LibraryFolders(steam.Root);
        var apps = folders.SelectMany(SteamFiles.ReadManifests).ToList();

        Assert.Equal(2, folders.Count);
        var stardew = Assert.Single(apps, a => a.AppId == 413150);
        Assert.Equal(Path.Combine(steam.Root, "steamapps", "common", "Stardew Valley"), stardew.InstallDirectory);
        Assert.True(stardew.IsFullyInstalled);
        Assert.Equal(1L << 30, stardew.SizeOnDisk);
        var cjk = Assert.Single(apps, a => a.AppId == 1567800);
        Assert.Equal("星空列车与白的旅行", cjk.Name);
        Assert.Equal(library, cjk.LibraryFolder);
        Assert.False(cjk.IsFullyInstalled);

        var account = Assert.Single(SteamFiles.ReadAccounts(steam.Root));
        Assert.Equal(12345, account.AccountId);
        Assert.Equal("玩家", account.PersonaName);
        Assert.True(account.MostRecent);
    }

    [Fact]
    public void Reads_play_time_from_localconfig()
    {
        var steam = new FakeSteam(Path.Combine(_dir, "Steam"));
        steam.AddAccount(12345, "me");
        var last = new DateTimeOffset(2026, 11, 24, 20, 0, 0, TimeSpan.Zero);
        steam.SetPlaytime(12345, 601150, 2417, last);

        var playtime = SteamFiles.ReadPlaytime(steam.Root, 12345)!;

        Assert.Equal(new SteamPlaytime(601150, 2417, last), playtime[601150]);
        Assert.False(playtime.ContainsKey(7)); // only cloud data
        Assert.Null(SteamFiles.ReadPlaytime(steam.Root, 999));
    }

    [Fact]
    public void Finds_cached_artwork_in_old_and_new_layouts()
    {
        var steam = new FakeSteam(Path.Combine(_dir, "Steam"));
        steam.AddArtwork("10_library_600x900.jpg");
        steam.AddArtwork("10_library_hero.jpg");
        steam.AddArtwork("20/library_hero_blur.jpg");
        var hero = steam.AddArtwork("20/abc/library_hero.jpg");
        var english = steam.AddArtwork("20/library_600x900.jpg");
        var chinese = steam.AddArtwork("20/def/library_600x900_schinese.jpg");
        var logo = steam.AddArtwork("20/logo_schinese.png");

        var old = SteamFiles.FindLocalArtwork(steam.Root, 10);
        Assert.EndsWith("10_library_600x900.jpg", old.Cover, StringComparison.Ordinal);
        Assert.EndsWith("10_library_hero.jpg", old.Hero, StringComparison.Ordinal);
        Assert.Null(old.Logo);

        var zh = SteamFiles.FindLocalArtwork(steam.Root, 20, "schinese");
        Assert.Equal(chinese, zh.Cover);
        Assert.Equal(hero, zh.Hero);
        Assert.Equal(logo, zh.Logo);

        var en = SteamFiles.FindLocalArtwork(steam.Root, 20, "english");
        Assert.Equal(english, en.Cover);
        Assert.Equal(logo, en.Logo); // only a localized logo exists

        Assert.Equal(new SteamLocalArtwork(null, null, null), SteamFiles.FindLocalArtwork(steam.Root, 30));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(28)]
    public void Reads_types_and_localized_names_from_appinfo(int version)
    {
        var steam = new FakeSteam(Path.Combine(_dir, "Steam"));
        steam.WriteAppInfo(
        [
            (228980, "Tool", "Steamworks Common Redistributables", null),
            (365670, "Application", "Blender", null),
            (2052410, "Game", "WITCH ON THE HOLY NIGHT", new Dictionary<string, string> { ["schinese"] = "魔法使之夜", ["japanese"] = "魔法使いの夜" }),
        ], version);

        var info = SteamAppInfoReader.Read(steam.Root, new HashSet<int> { 365670, 2052410, 999 });

        Assert.Equal(2, info.Count);
        Assert.Equal("application", info[365670].Type);
        Assert.Equal("game", info[2052410].Type);
        Assert.Equal("魔法使之夜", info[2052410].NameFor("zh-Hans"));
        Assert.Equal("魔法使いの夜", info[2052410].NameFor("ja"));
        Assert.Equal("WITCH ON THE HOLY NIGHT", info[2052410].NameFor("en"));
    }

    [Fact]
    public void Unknown_appinfo_versions_are_ignored()
    {
        var steam = new FakeSteam(Path.Combine(_dir, "Steam"));
        Directory.CreateDirectory(Path.Combine(steam.Root, "appcache"));
        File.WriteAllBytes(Path.Combine(steam.Root, "appcache", "appinfo.vdf"), [0x30, 0x44, 0x56, 0x07, 1, 0, 0, 0]);

        Assert.Empty(SteamAppInfoReader.Read(steam.Root, new HashSet<int> { 1 }));
        Assert.Empty(SteamAppInfoReader.Read(Path.Combine(_dir, "missing"), new HashSet<int> { 1 }));
    }

    [Fact]
    public void Detects_install_kind_from_path()
    {
        Assert.Equal(SteamInstallKind.Flatpak, SteamLocator.DetectKind("/home/u/.var/app/com.valvesoftware.Steam/.local/share/Steam"));
        Assert.Equal(SteamInstallKind.Snap, SteamLocator.DetectKind("/home/u/snap/steam/common/.local/share/Steam"));
        Assert.Equal(SteamInstallKind.Native, SteamLocator.DetectKind(Path.Combine(_dir, "Steam")));
        Assert.Contains(SteamLocator.LinuxRootCandidates("/home/u"), c => c.Contains("snap", StringComparison.Ordinal));
    }

    [Fact]
    public void Symlinked_roots_are_found_once()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var steam = new FakeSteam(Path.Combine(_dir, "real"));
        var link = Path.Combine(_dir, "link");
        Directory.CreateSymbolicLink(link, steam.Root);

        var installs = SteamLocator.FindInstalls([link, steam.Root, Path.Combine(_dir, "none")], isWindows: false);

        Assert.Equal(link, Assert.Single(installs).Root);
    }
}

public class SteamRulesTests
{
    [Theory]
    [InlineData(228980, "Steamworks Common Redistributables", "tool", SteamAppCategory.Tool)]
    [InlineData(1, "Proton 9.0", null, SteamAppCategory.Tool)]
    [InlineData(2, "Steam Linux Runtime 3.0 (sniper)", null, SteamAppCategory.Tool)]
    [InlineData(3, "Some Config", "config", SteamAppCategory.Tool)]
    [InlineData(365670, "Blender", "application", SteamAppCategory.Other)]
    [InlineData(4801200, "OST", "music", SteamAppCategory.Other)]
    [InlineData(4027870, "Demo", "demo", SteamAppCategory.Game)]
    [InlineData(413150, "Stardew Valley", "game", SteamAppCategory.Game)]
    [InlineData(5, "Unknown", null, SteamAppCategory.Game)]
    public void Categorizes_apps(int appId, string name, string? type, SteamAppCategory expected)
    {
        Assert.Equal(expected, SteamService.Categorize(appId, name, type));
    }

    [Fact]
    public void Launch_commands_follow_the_install_kind()
    {
        const string uri = "steam://rungameid/10";
        Assert.Equal(["/usr/bin/steam", uri], SteamService.CommandFor(SteamInstallKind.Native, uri, _ => "/usr/bin/steam"));
        Assert.Equal(["xdg-open", uri], SteamService.CommandFor(SteamInstallKind.Native, uri, _ => null));
        Assert.Equal(["flatpak", "run", "com.valvesoftware.Steam", uri], SteamService.CommandFor(SteamInstallKind.Flatpak, uri, _ => null));
        Assert.Equal(["snap", "run", "steam", uri], SteamService.CommandFor(SteamInstallKind.Snap, uri, _ => null));
        Assert.Equal([uri], SteamService.CommandFor(SteamInstallKind.Windows, uri, _ => null));
    }

    [Theory]
    [InlineData("zh-Hans", "schinese")]
    [InlineData("zh-Hant", "tchinese")]
    [InlineData("ja", "japanese")]
    [InlineData("en-US", "english")]
    [InlineData("xx", null)]
    public void Maps_cultures_to_steam_languages(string culture, string? expected)
    {
        Assert.Equal(expected, SteamLanguage.FromCulture(culture));
    }
}

public class SteamLaunchPlanTests
{
    private static Game SteamGame(bool installed = true)
    {
        var game = new Game { Kind = GameKind.Steam, Title = "Celeste", SteamAppId = 504230, InstallDirectory = "/nonexistent/Celeste", IsInstalled = installed };
        game.LaunchProfiles.Add(new LaunchProfile { GameId = game.Id, IsDefault = true, Executable = "steam://rungameid/504230" });
        return game;
    }

    private static LaunchPlan Build(Game game, IReadOnlyList<string>? command) =>
        LaunchPlanBuilder.Build(game, game.DefaultProfile!, null, false, _ => false, _ => false, steamCommand: command);

    [Fact]
    public void Steam_games_are_started_by_steam()
    {
        var plan = Build(SteamGame(), ["steam", "steam://rungameid/504230"]);

        Assert.Equal(504230, plan.SteamAppId);
        Assert.Equal(["steam", "steam://rungameid/504230"], plan.Command);
        Assert.False(plan.UsesRunner);
        Assert.Empty(plan.EnvironmentSet);
    }

    [Fact]
    public void Missing_steam_or_uninstalled_games_are_reported()
    {
        Assert.Equal(LaunchError.SteamNotFound, Assert.Throws<LaunchException>(() => Build(SteamGame(), null)).Error);
        Assert.Equal(LaunchError.NotInstalled, Assert.Throws<LaunchException>(() => Build(SteamGame(installed: false), ["steam", "x"])).Error);
    }
}

public class SteamPlaytimeRulesTests
{
    private static readonly Guid GameId = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static SteamPlaytimeSnapshot Previous(int minutes, DateTimeOffset? lastPlayed, DateTimeOffset capturedAt) =>
        new() { AccountId = 1, AppId = 10, TotalMinutes = minutes, LastPlayed = lastPlayed, CapturedAt = capturedAt };

    private static PlaySession Tracked(DateTimeOffset start, TimeSpan duration) => new()
    {
        GameId = GameId,
        StartedAt = start,
        EndedAt = start + duration,
        DurationSeconds = (long)duration.TotalSeconds,
        Source = SessionSource.Tracked,
        State = SessionState.Completed,
    };

    [Fact]
    public void Play_time_outside_vintner_becomes_an_estimated_session()
    {
        var previous = Previous(100, T0.AddDays(-10), T0);
        var current = new SteamPlaytime(10, 160, T0.AddDays(1));

        var session = SteamPlaytimeRules.EstimateMissingSession(GameId, previous, current, [], T0.AddDays(2))!;

        Assert.Equal(SessionSource.SteamDelta, session.Source);
        Assert.Equal(3600, session.DurationSeconds);
        Assert.Equal(T0.AddDays(1), session.EndedAt);
        Assert.Equal(T0.AddDays(1).AddHours(-1), session.StartedAt);
    }

    [Fact]
    public void Tracked_sessions_are_not_counted_twice()
    {
        var previous = Previous(100, T0.AddDays(-10), T0);
        var current = new SteamPlaytime(10, 160, T0.AddDays(1));
        var now = T0.AddDays(2);

        // Vintner saw 40 of the 60 minutes.
        var partial = SteamPlaytimeRules.EstimateMissingSession(GameId, previous, current, [Tracked(T0.AddHours(2), TimeSpan.FromMinutes(40))], now)!;
        Assert.Equal(20 * 60, partial.DurationSeconds);

        // Vintner saw everything (Steam rounds to minutes).
        Assert.Null(SteamPlaytimeRules.EstimateMissingSession(GameId, previous, current, [Tracked(T0.AddHours(2), TimeSpan.FromMinutes(59.5))], now));
    }

    [Fact]
    public void Sessions_already_in_the_previous_snapshot_are_not_subtracted()
    {
        // Session at T0-2h was flushed by Steam before the snapshot (LastPlayed = its start).
        var start = T0.AddHours(-2);
        var previous = Previous(100, start, T0);
        var current = new SteamPlaytime(10, 130, T0.AddDays(1));

        var session = SteamPlaytimeRules.EstimateMissingSession(GameId, previous, current, [Tracked(start.AddSeconds(5), TimeSpan.FromMinutes(45))], T0.AddDays(2))!;

        Assert.Equal(30 * 60, session.DurationSeconds);
    }

    [Fact]
    public void Sessions_steam_had_not_written_yet_are_subtracted()
    {
        // Session ended before the snapshot, but Steam wrote localconfig.vdf later.
        var previous = Previous(100, T0.AddDays(-10), T0);
        var current = new SteamPlaytime(10, 145, T0.AddHours(-2));

        Assert.Null(SteamPlaytimeRules.EstimateMissingSession(GameId, previous, current, [Tracked(T0.AddHours(-3), TimeSpan.FromMinutes(45))], T0.AddDays(1)));
    }

    [Fact]
    public void No_increase_means_no_session()
    {
        var previous = Previous(100, T0, T0);
        Assert.Null(SteamPlaytimeRules.EstimateMissingSession(GameId, previous, new SteamPlaytime(10, 100, T0), [], T0.AddDays(1)));
        Assert.Null(SteamPlaytimeRules.EstimateMissingSession(GameId, previous, new SteamPlaytime(10, 101, T0), [], T0.AddDays(1)));
    }

    [Theory]
    [InlineData(PlaytimeMode.Inherit, PlaytimeMode.Steam, PlaytimeMode.Steam, 6000)]
    [InlineData(PlaytimeMode.Vintner, PlaytimeMode.Steam, PlaytimeMode.Vintner, 600)]
    [InlineData(PlaytimeMode.Both, PlaytimeMode.Vintner, PlaytimeMode.Both, 6000)]
    public void Summary_uses_the_effective_mode(PlaytimeMode gameMode, PlaytimeMode global, PlaytimeMode expectedMode, long expectedSeconds)
    {
        var game = new Game { Kind = GameKind.Steam, PlaytimeSeconds = 600, SteamPlaytimeMinutes = 100, PlaytimeMode = gameMode };

        var summary = SteamPlaytimeRules.Summarize(game, global);

        Assert.Equal(expectedMode, summary.Mode);
        Assert.Equal(expectedSeconds, summary.PrimarySeconds);
    }

    [Fact]
    public void Non_steam_games_always_use_vintner_time()
    {
        var game = new Game { Kind = GameKind.Native, PlaytimeSeconds = 600, SteamPlaytimeMinutes = 100 };

        var summary = SteamPlaytimeRules.Summarize(game, PlaytimeMode.Steam);

        Assert.Equal(PlaytimeMode.Vintner, summary.Mode);
        Assert.Equal(600, summary.PrimarySeconds);
        Assert.Null(summary.SteamSeconds);
    }
}
