using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core;
using Vintner.Core.Games;
using Vintner.Core.Installation;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Steam;
using Vintner.Core.Tasks;
using Vintner.Infrastructure.Persistence;
using Vintner.Tests.Common;

namespace Vintner.Infrastructure.Tests.Installation;

/// <summary>The installation flow with a fake installer that "installs" into a fake prefix.</summary>
public sealed class InstallerServiceTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private FakeHost _host = null!;
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = new FakeHost(Path.Combine(_temp.Path, "prefix"));
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.RemoveAll<IMetadataProvider>();
        services.RemoveAll<IArtworkProvider>();
        services.AddSingleton<IInstallerHost>(_host);
        services.AddSingleton(new SteamEnvironment([Path.Combine(_temp.Path, "Steam")], false, _ => null));
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
        await _services.GetRequiredService<Core.Settings.ISettingsService>().LoadAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Installed_program_is_found_and_added()
    {
        var installer = _services.GetRequiredService<InstallerService>();
        var setup = Path.Combine(_temp.Path, "downloads", "setup.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(setup)!);
        await File.WriteAllTextAsync(setup, "MZ", Ct);

        var session = installer.Start(setup, null);
        Assert.Equal(BackgroundTaskState.Succeeded, await session.Task.Completion);
        var candidates = await installer.AnalyzeAsync(session, Ct);

        var best = candidates[0];
        Assert.EndsWith("game.exe", best.Executable, StringComparison.Ordinal);
        Assert.Equal("Great Game", best.Title);
        Assert.Equal("-windowed", best.Arguments);

        var game = await installer.AddGameAsync(session, best, "Great Game", Ct);
        Assert.Equal(Path.GetDirectoryName(best.Executable), game.InstallDirectory);
        Assert.Equal("-windowed", game.DefaultProfile!.Arguments);
        Assert.Equal(setup, _host.Ran);
    }

    [Fact]
    public async Task A_disc_is_copied_shown_as_a_drive_and_removed_after_the_installation()
    {
        var image = Path.Combine(_temp.Path, "Great Game.iso");
        DiscImageTests.Build(image, "GREAT_1", ("setup.exe", "MZ"), ("data/背景.xp3", "disc data"), ("readme.txt", "x"));
        var discs = Path.Combine(_temp.Paths.CacheDirectory, "discs");
        Directory.CreateDirectory(Path.Combine(discs, "left-behind"));

        var session = _services.GetRequiredService<InstallerService>().Start(image, null);
        Assert.Equal(BackgroundTaskState.Succeeded, await session.Task.Completion);

        Assert.Equal("setup.exe", Path.GetFileName(_host.Ran));
        Assert.Equal("disc data", _host.DiscData);
        Assert.Equal(["insert GREAT_1", "run", "eject d:"], _host.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(discs));
        Assert.NotEmpty(await _services.GetRequiredService<InstallerService>().AnalyzeAsync(session, Ct));
    }

    [Fact]
    public async Task Stopping_the_wait_ejects_the_disc_too()
    {
        _host.Hang = true;
        var image = Path.Combine(_temp.Path, "game.iso");
        DiscImageTests.Build(image, "G", ("setup.exe", "MZ"), ("data/背景.xp3", "d"));
        var session = _services.GetRequiredService<InstallerService>().Start(image, null);
        await AsyncWait(() => _host.Started);

        session.Task.Cancel();
        Assert.Equal(BackgroundTaskState.Canceled, await session.Task.Completion);
        Assert.Equal("eject d:", _host.Calls[^1]);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_temp.Paths.CacheDirectory, "discs")));
    }

    [Fact]
    public async Task Stopping_the_wait_still_analyzes()
    {
        _host.Hang = true;
        var installer = _services.GetRequiredService<InstallerService>();
        var session = installer.Start(Path.Combine(_temp.Path, "setup.exe"), null);
        await AsyncWait(() => _host.Started);

        session.Task.Cancel();
        Assert.Equal(BackgroundTaskState.Canceled, await session.Task.Completion);

        Assert.NotEmpty(await installer.AnalyzeAsync(session, Ct));
    }

    private static async Task AsyncWait(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10, Ct);
        }
    }

    /// <summary>Installs "Great Game" with a start-menu shortcut into a fake prefix.</summary>
    private sealed class FakeHost(string prefix) : IInstallerHost
    {
        public string? Ran { get; private set; }

        public bool Hang { get; set; }

        public volatile bool Started;

        public List<string> Calls { get; } = [];

        public string? DiscData { get; private set; }

        public Task<string?> InsertDiscAsync(Prefix? p, string folder, string label, ITaskContext context)
        {
            Calls.Add("insert " + label);
            DiscData = File.ReadAllText(Path.Combine(folder, "data", "背景.xp3"));
            return Task.FromResult<string?>("d:");
        }

        public Task EjectDiscAsync(Prefix? p, string drive, ITaskContext context)
        {
            Calls.Add("eject " + drive);
            return Task.CompletedTask;
        }

        public IInstallEnvironment CreateEnvironment(Prefix? p)
        {
            Directory.CreateDirectory(Path.Combine(prefix, "drive_c", "Program Files"));
            return new PrefixInstallEnvironment(prefix);
        }

        public Task PrepareAsync(Prefix? p, ITaskContext context) => Task.CompletedTask;

        public async Task<int?> RunAsync(Prefix? p, string installer, ITaskContext context)
        {
            Ran = installer;
            Calls.Add("run");
            var dir = Path.Combine(prefix, "drive_c", "Program Files", "Great Game");
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(Path.Combine(dir, "game.exe"), Pe(), context.CancellationToken);
            var menu = Path.Combine(prefix, "drive_c", "users", "steamuser", "AppData", "Roaming", "Microsoft", "Windows", "Start Menu", "Programs");
            Directory.CreateDirectory(menu);
            await File.WriteAllBytesAsync(Path.Combine(menu, "Great Game.lnk"), Lnk(@"C:\Program Files\Great Game\game.exe", "-windowed"), context.CancellationToken);
            Started = true;
            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, context.CancellationToken);
            }

            return 0;
        }
    }

    internal static byte[] Pe()
    {
        var data = new byte[0x1200];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(data, 0x3C);
        "PE\0\0"u8.ToArray().CopyTo(data, 0x80);
        BitConverter.GetBytes((ushort)0x8664).CopyTo(data, 0x84);
        BitConverter.GetBytes((ushort)0x20B).CopyTo(data, 0x80 + 24);
        BitConverter.GetBytes((ushort)2).CopyTo(data, 0x80 + 24 + 68);
        return data;
    }

    /// <summary>A minimal Unicode shell link with a local base path and arguments.</summary>
    internal static byte[] Lnk(string target, string arguments)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(0x4C);
        w.Write(new byte[16]);
        w.Write(0x2u | 0x20u | 0x80u);
        w.Write(new byte[52]);
        var unicode = Encoding.Unicode.GetBytes(target + "\0");
        const int header = 0x24;
        var size = header + 2 + 2 + unicode.Length + 2;
        w.Write(size);
        w.Write(header);
        w.Write(1);
        w.Write(header);          // volume id offset (unused)
        w.Write(header + 2);      // ANSI base path ("")
        w.Write(0);
        w.Write(header + 3);      // ANSI suffix ("")
        w.Write(header + 4);      // Unicode base path
        w.Write(header + 4 + unicode.Length); // Unicode suffix
        w.Write((short)0);
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write(unicode);
        w.Write((short)0);
        w.Write((ushort)arguments.Length);
        w.Write(Encoding.Unicode.GetBytes(arguments));
        return ms.ToArray();
    }
}

public sealed class ShortcutImportTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.RemoveAll<IMetadataProvider>();
        services.RemoveAll<IArtworkProvider>();
        services.AddSingleton(new SteamEnvironment([Path.Combine(_temp.Path, "Steam")], false, _ => null));
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
        await _services.GetRequiredService<Core.Settings.ISettingsService>().LoadAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Shortcut_becomes_a_game_with_launch_options_and_steam_artwork()
    {
        var steam = new FakeSteam(Path.Combine(_temp.Path, "Steam"));
        steam.AddAccount(42, "me");
        var gameDir = Path.Combine(_temp.Path, "games", "Tool");
        Directory.CreateDirectory(gameDir);
        var exe = Path.Combine(gameDir, OperatingSystem.IsWindows() ? "tool.exe" : "tool.sh");
        await File.WriteAllTextAsync(exe, OperatingSystem.IsWindows() ? "MZ" : "#!/bin/sh\n", Ct);
        var grid = Path.Combine(steam.Root, "userdata", "42", "config", "grid");
        Directory.CreateDirectory(grid);
        await File.WriteAllBytesAsync(Path.Combine(grid, "3000000000p.png"), [0x89, 0x50, 0x4E, 0x47], Ct);
        var shortcut = new SteamShortcut
        {
            AppId = 3000000000,
            Name = "My Tool",
            Executable = exe,
            StartDirectory = gameDir,
            LaunchOptions = "gamemoderun %command% --fast",
            SteamRoot = steam.Root,
            AccountId = 42,
        };

        var game = await _services.GetRequiredService<SteamShortcutImporter>().ImportAsync(shortcut, reusePrefix: true, Ct);

        var stored = (await _services.GetRequiredService<LibraryService>().GetAsync(game.Id, Ct))!;
        Assert.Equal("My Tool", stored.Title);
        Assert.Equal(gameDir, stored.InstallDirectory);
        Assert.Equal("gamemoderun %command% --fast", stored.DefaultProfile!.Settings.CommandTemplate);
        Assert.Null(stored.DefaultProfile.Arguments);
        Assert.Equal("SteamGrid", stored.Cover!.Source);
        Assert.True(stored.IsLocked(MetadataFields.Cover));
    }
}

public sealed class PrefixMigrationTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Prefixes_from_before_templates_are_readable()
    {
        var ct = TestContext.Current.CancellationToken;
        _temp.Paths.EnsureCreated();
        var options = new DbContextOptionsBuilder<VintnerDbContext>().UseSqlite($"Data Source={_temp.Paths.DatabasePath}").Options;
        await using (var db = new VintnerDbContext(options))
        {
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(db);
            await migrator.MigrateAsync(db.Database.GetMigrations().Last(m => m.EndsWith("_AddSteam", StringComparison.Ordinal)), ct);
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Prefixes (Id, Name, Path, RunnerType, RunnerRef, IsShared, IsExternal, CreatedAt, Settings) " +
                "VALUES ('6f1c1f8e-0000-0000-0000-000000000002', 'Old', '/p/old', 'Proton', 'default', 0, 0, 0, '{{}}')",
                ct);
            await db.Database.MigrateAsync(ct);
        }

        await using (var db = new VintnerDbContext(options))
        {
            var prefix = await db.Prefixes.SingleAsync(ct);
            Assert.Null(prefix.TemplateId);
            Assert.Empty(prefix.InstalledFonts);
            Assert.Empty(prefix.FontReplacements);
        }
    }
}

public sealed class CollectionServiceTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.RemoveAll<IMetadataProvider>();
        services.RemoveAll<IArtworkProvider>();
        services.AddSingleton(new SteamEnvironment([Path.Combine(_temp.Path, "Steam")], false, _ => null));
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
        await _services.GetRequiredService<Core.Settings.ISettingsService>().LoadAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Collections_round_trip_and_lose_removed_games()
    {
        var collections = _services.GetRequiredService<CollectionService>();
        var library = _services.GetRequiredService<LibraryService>();
        var a = new Game { Title = "A", Kind = GameKind.Native, InstallDirectory = _temp.Path, Tags = ["ADV"] };
        var b = new Game { Title = "B", Kind = GameKind.Native, InstallDirectory = _temp.Path };
        await library.AddAsync(a, Ct);
        await library.AddAsync(b, Ct);

        var manual = await collections.CreateAsync("Favourites 2026", null, [a.Id], Ct);
        var smart = await collections.CreateAsync("ADV", new CollectionRule { Conditions = [new(RuleField.Tag, RuleOperator.Contains, "adv")] }, cancellationToken: Ct);
        await collections.SetMembershipAsync(manual.Id, [b.Id], member: true, Ct);

        var all = await collections.GetAllAsync(Ct);
        Assert.Equal(["Favourites 2026", "ADV"], all.Select(c => c.Name));
        Assert.Equal([a.Id, b.Id], all[0].GameIds);
        Assert.True(all[1].IsSmart);
        Assert.Equal(RuleField.Tag, all[1].Rule!.Conditions[0].Field);
        Assert.True(collections.Contains(all[1], a));
        Assert.False(collections.Contains(all[1], b));

        var changed = new TaskCompletionSource();
        collections.Changed += (_, _) => changed.TrySetResult();
        await library.DeleteAsync(b.Id, deleteFiles: false, Ct);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal([a.Id], (await collections.GetAllAsync(Ct))[0].GameIds);

        await collections.DeleteAsync(smart.Id, Ct);
        Assert.Single(await collections.GetAllAsync(Ct));
    }
}

public sealed class LibraryArchiveTests : IAsyncDisposable
{
    private readonly TempDirectory _a = new();
    private readonly TempDirectory _b = new();
    private readonly List<ServiceProvider> _providers = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<ServiceProvider> MachineAsync(TempDirectory temp)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.RemoveAll<IMetadataProvider>();
        services.RemoveAll<IArtworkProvider>();
        services.AddSingleton(new SteamEnvironment([Path.Combine(temp.Path, "Steam")], false, _ => null));
        services.AddSingleton(new Core.Platform.ShortcutDirectories(Path.Combine(temp.Path, "apps"), Path.Combine(temp.Path, "desktop")));
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        await provider.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
        await provider.GetRequiredService<Core.Settings.ISettingsService>().LoadAsync(Ct);
        return provider;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var provider in _providers)
        {
            await provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        _a.Dispose();
        _b.Dispose();
    }

    [Fact]
    public async Task Library_moves_to_another_machine()
    {
        // Machine A: two games with a cover, sessions, a collection and settings.
        var a = await MachineAsync(_a);
        var library = a.GetRequiredService<LibraryService>();
        var oldGames = Path.Combine(_a.Path, "Games");
        var sakura = new Game { Title = "サクラノ詩", Kind = GameKind.Translated, InstallDirectory = Path.Combine(oldGames, "Sakura"), Tags = ["ADV"] };
        sakura.LaunchProfiles.Add(new LaunchProfile { Name = "Default", IsDefault = true, Executable = "sakura.exe" });
        var hollow = new Game { Title = "Hollow Knight", Kind = GameKind.Native, InstallDirectory = Path.Combine(oldGames, "Hollow") };
        await library.AddAsync(sakura, Ct);
        await library.AddAsync(hollow, Ct);
        var media = a.GetRequiredService<MetadataService>().MediaDirectory(sakura.Id);
        Directory.CreateDirectory(media);
        var cover = Path.Combine(media, "cover-abc.png");
        await File.WriteAllBytesAsync(cover, [1, 2, 3], Ct);
        sakura.Cover = new MediaRef { LocalPath = cover, Source = "VNDB" };
        await library.UpdateAsync(sakura, Ct);
        var sessions = a.GetRequiredService<IPlaySessionRepository>();
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        await sessions.CompleteAsync(new PlaySession { GameId = sakura.Id, StartedAt = start, EndedAt = start.AddHours(2), LastHeartbeatAt = start.AddHours(2), DurationSeconds = 7200, State = SessionState.Completed }, Ct);
        await a.GetRequiredService<CollectionService>().CreateAsync("Favourites", null, [sakura.Id, hollow.Id], Ct);
        await a.GetRequiredService<Core.Settings.ISettingsService>().UpdateAsync(s => s with { Language = "ja", Install = s.Install with { GamesDirectory = oldGames } }, Ct);
        var archive = Path.Combine(_a.Path, "vintner-export.zip");
        var manifest = await a.GetRequiredService<ILibraryArchive>().ExportAsync(archive, includeMedia: true, Ct);
        Assert.Equal(2, manifest.Games);
        Assert.True(manifest.HasMedia);

        // Machine B: games live elsewhere.
        var b = await MachineAsync(_b);
        var archives = b.GetRequiredService<ILibraryArchive>();
        var preview = await archives.PreviewAsync(archive, Ct);
        Assert.Equal(2, preview.NewGames);
        Assert.Equal(2, preview.MissingDirectories);
        Assert.Equal([oldGames], preview.SuggestedPrefixes);

        var newGames = Path.Combine(_b.Path, "Games");
        var result = await archives.ImportAsync(archive, new ImportOptions { Mappings = [new PathMapping(oldGames, newGames)], ImportSettings = true }, Ct);
        Assert.Equal(new ImportResult(2, 0, 0, 1, 1), result);

        var imported = (await b.GetRequiredService<LibraryService>().GetAsync(sakura.Id, Ct))!;
        Assert.Equal(Path.Combine(newGames, "Sakura"), imported.InstallDirectory);
        Assert.Equal(7200, imported.PlaytimeSeconds);
        Assert.Equal("sakura.exe", imported.DefaultProfile!.Executable);
        Assert.StartsWith(_b.Path, imported.Cover!.LocalPath!, StringComparison.Ordinal);
        Assert.True(File.Exists(imported.Cover.LocalPath));
        Assert.Single(await b.GetRequiredService<IPlaySessionRepository>().GetForGameAsync(sakura.Id, Ct));
        var collection = Assert.Single(await b.GetRequiredService<CollectionService>().GetAllAsync(Ct));
        Assert.Equal(2, collection.GameIds.Count);
        var settings = b.GetRequiredService<Core.Settings.ISettingsService>().Current;
        Assert.Equal("ja", settings.Language);
        Assert.Equal(newGames, settings.Install.GamesDirectory);
        Assert.True(settings.OnboardingCompleted);

        // Importing again: skip, keep both, overwrite.
        Assert.Equal(new ImportResult(0, 0, 2, 0, 0), await archives.ImportAsync(archive, new ImportOptions(), Ct));
        Assert.Single(await b.GetRequiredService<CollectionService>().GetAllAsync(Ct));

        var both = await archives.ImportAsync(archive, new ImportOptions { Conflict = ImportConflict.KeepBoth }, Ct);
        Assert.Equal(2, both.Added);
        var all = await b.GetRequiredService<LibraryService>().GetAllAsync(Ct);
        Assert.Equal(4, all.Count);
        var copy = all.Single(g => g.Title == "サクラノ詩" && g.Id != sakura.Id);
        Assert.Contains(copy.Id.ToString("N"), copy.Cover!.LocalPath!, StringComparison.Ordinal);
        Assert.True(File.Exists(copy.Cover.LocalPath));

        var overwrite = await archives.ImportAsync(archive, new ImportOptions { Conflict = ImportConflict.Overwrite }, Ct);
        Assert.Equal(2, overwrite.Replaced);
        Assert.Single(await b.GetRequiredService<IPlaySessionRepository>().GetForGameAsync(sakura.Id, Ct));
    }

    [Fact]
    public async Task Other_files_are_rejected()
    {
        var b = await MachineAsync(_b);
        var path = Path.Combine(_b.Path, "not-an-export.zip");
        await using (var stream = File.Create(path))
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
        {
            zip.CreateEntry("hello.txt");
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => b.GetRequiredService<ILibraryArchive>().PreviewAsync(path, Ct));
        await File.WriteAllTextAsync(path, "garbage", Ct);
        await Assert.ThrowsAsync<InvalidDataException>(() => b.GetRequiredService<ILibraryArchive>().PreviewAsync(path, Ct));
    }
}
