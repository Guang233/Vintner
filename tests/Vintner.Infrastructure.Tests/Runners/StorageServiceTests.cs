using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.Core.Storage;
using Vintner.Core.Tasks;
using Vintner.Core.Tracking;
using Vintner.Infrastructure.Persistence;
using Vintner.Tests.Common;

namespace Vintner.Infrastructure.Tests.Runners;

/// <summary>Prefixes and runners in folders the user chose (docs/modules/03-prefix.md §2.1).</summary>
public sealed class StorageServiceTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private readonly List<string> _extra = [];
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StorageService Storage => _services.GetRequiredService<StorageService>();

    private PrefixService Prefixes => _services.GetRequiredService<PrefixService>();

    private RunnerService Runners => _services.GetRequiredService<RunnerService>();

    private LibraryService Library => _services.GetRequiredService<LibraryService>();

    private ISettingsService Settings => _services.GetRequiredService<ISettingsService>();

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes and runners exist only on Linux.");
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.AddSingleton(new RunnerPaths
        {
            ManagedRoot = Path.Combine(_temp.Path, "data", "runners"),
            ToolsRoot = Path.Combine(_temp.Path, "data", "tools"),
            DownloadsDirectory = Path.Combine(_temp.Path, "cache", "downloads"),
            SearchPath = Path.Combine(_temp.Path, "bin"),
        });
        services.AddSingleton<RunnerService>();
        services.AddSingleton<PrefixService>();
        services.AddSingleton<StorageService>();
        services.AddSingleton<IGameProcessHost, NoProcesses>();
        services.AddSingleton(new Vintner.Core.Steam.SteamEnvironment([], IsWindows: false, _ => null));
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        _temp.Dispose();
        foreach (var directory in _extra.Where(Directory.Exists))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private void AddRunner(string name)
    {
        var directory = Path.Combine(Runners.ManagedRoot, "proton", name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "proton"), string.Empty);
        File.WriteAllText(Path.Combine(directory, RunnerDiscovery.InstalledMarker), string.Empty);
        Runners.Refresh();
    }

    /// <summary>A game installed inside its own prefix.</summary>
    private async Task<(Game Game, Prefix Prefix)> AddGameInPrefixAsync()
    {
        var game = await Library.AddAsync(new AddGameRequest
        {
            Title = "千恋万花",
            Kind = GameKind.Translated,
            InstallDirectory = "/games/vn",
            MainExecutable = "/games/vn/vn.exe",
        }, Ct);
        var prefix = await Prefixes.EnsureForGameAsync(game, Ct);
        var directory = Path.Combine(prefix.Path, "drive_c", "ゲーム");
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(prefix.Path, "dosdevices"));
        File.CreateSymbolicLink(Path.Combine(prefix.Path, "dosdevices", "c:"), "../drive_c");
        await File.WriteAllTextAsync(Path.Combine(directory, "vn.exe"), "game", Ct);
        game = (await Library.GetAsync(game.Id, Ct))!;
        game.InstallDirectory = directory;
        game.LaunchProfiles[0].Executable = Path.Combine(directory, "vn.exe");
        await Library.UpdateAsync(game, Ct);
        return (game, prefix);
    }

    private async Task<BackgroundTask> MoveAsync(StorageKind kind)
    {
        var task = await Storage.MoveHereAsync(kind, Ct);
        await task.Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        return task;
    }

    private async Task AssertMovedAsync(Game game, Prefix prefix, string root)
    {
        var moved = (await Prefixes.GetAsync(prefix.Id, Ct))!;
        Assert.StartsWith(root + "/", moved.Path, StringComparison.Ordinal);
        Assert.False(Directory.Exists(prefix.Path));
        Assert.Equal("../drive_c", new FileInfo(Path.Combine(moved.Path, "dosdevices", "c:")).LinkTarget);
        var after = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Equal(Path.Combine(moved.Path, "drive_c", "ゲーム"), after.InstallDirectory);
        Assert.Equal("game", await File.ReadAllTextAsync(after.LaunchProfiles[0].Executable, Ct));
        Assert.DoesNotContain(Directory.GetDirectories(root), d => d.EndsWith(".vintner-moving", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Prefixes_stay_until_moved_and_games_inside_follow()
    {
        var (game, prefix) = await AddGameInPrefixAsync();
        var folder = Path.Combine(_temp.Path, "big disk");

        Assert.Equal(folder, await Storage.UseAsync(StorageKind.Prefixes, folder, Ct));
        Assert.False(Storage.IsDefault(StorageKind.Prefixes));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
        Assert.Equal(1, await Storage.CountElsewhereAsync(StorageKind.Prefixes, Ct));
        Assert.True(Directory.Exists(prefix.Path));

        Assert.Equal(BackgroundTaskState.Succeeded, (await MoveAsync(StorageKind.Prefixes)).State);

        await AssertMovedAsync(game, prefix, folder);
        Assert.Equal(0, await Storage.CountElsewhereAsync(StorageKind.Prefixes, Ct));

        // Back to the default place: the folder left behind is still Vintner's.
        await Storage.UseAsync(StorageKind.Prefixes, null, Ct);
        Assert.Equal(1, await Storage.CountElsewhereAsync(StorageKind.Prefixes, Ct));
        var inFolder = (await Prefixes.GetAsync(prefix.Id, Ct))!;
        await MoveAsync(StorageKind.Prefixes);
        await AssertMovedAsync(game, inFolder, Path.Combine(_temp.Path, "data", "prefixes"));
    }

    [Fact]
    public async Task Prefixes_are_copied_to_another_file_system()
    {
        Assert.SkipUnless(Directory.Exists("/dev/shm"), "No second file system.");
        var folder = Path.Combine("/dev/shm", "vintner-test-" + Guid.NewGuid().ToString("N"));
        _extra.Add(folder);
        var (game, prefix) = await AddGameInPrefixAsync();

        await Storage.UseAsync(StorageKind.Prefixes, folder, Ct);
        var task = await MoveAsync(StorageKind.Prefixes);

        Assert.True(task.State == BackgroundTaskState.Succeeded, task.Error?.ToString());
        await AssertMovedAsync(game, prefix, folder);
    }

    [Fact]
    public async Task Runners_are_found_in_every_folder_and_can_be_moved()
    {
        AddRunner("GE-Proton11-1");
        var folder = Path.Combine(_temp.Path, "runners elsewhere");
        await Storage.UseAsync(StorageKind.Runners, folder, Ct);
        AddRunner("GE-Proton11-2");

        Assert.Equal(["GE-Proton11-1", "GE-Proton11-2"], Runners.Runners.Select(r => Path.GetFileName(r.Path)).Order());
        Assert.Equal(1, await Storage.CountElsewhereAsync(StorageKind.Runners, Ct));

        await MoveAsync(StorageKind.Runners);

        Assert.All(Runners.Runners, r => Assert.StartsWith(folder + "/", r.Path, StringComparison.Ordinal));
        Assert.Equal(2, Runners.Runners.Count);
    }

    [Fact]
    public async Task A_folder_with_other_things_in_it_gets_a_subfolder()
    {
        var folder = Path.Combine(_temp.Path, "stuff");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "photo.jpg"), "x", Ct);

        Assert.Equal(Path.Combine(folder, "Vintner", "prefixes"), await Storage.UseAsync(StorageKind.Prefixes, folder, Ct));
        Assert.Equal(Path.Combine(folder, "Vintner", "runners"), await Storage.UseAsync(StorageKind.Runners, folder, Ct));
    }

    [Fact]
    public async Task Unusable_folders_are_refused_and_nothing_changes()
    {
        var (_, prefix) = await AddGameInPrefixAsync();

        var inside = await Assert.ThrowsAsync<RunnerException>(() => Storage.UseAsync(StorageKind.Prefixes, Path.Combine(prefix.Path, "new"), Ct));
        Assert.Equal("Storage.Error.InUse", inside.UserMessage!.Key);

        // /proc takes no files, whoever runs the tests.
        var readOnly = await Assert.ThrowsAsync<RunnerException>(() => Storage.UseAsync(StorageKind.Prefixes, "/proc/vintner", Ct));
        Assert.Equal("Storage.Error.NotSuitable", readOnly.UserMessage!.Key);
        Assert.True(Storage.IsDefault(StorageKind.Prefixes));
        Assert.Null(Settings.Current.Prefixes.Directory);
    }

    [Fact]
    public async Task Games_wait_while_things_are_moved()
    {
        var (game, _) = await AddGameInPrefixAsync();
        using (Prefixes.HoldLaunches())
        {
            var error = await Assert.ThrowsAsync<LaunchException>(() => Prefixes.PrepareAsync(game, Ct));
            Assert.Equal("Storage.Error.Moving", error.UserMessage!.Key);
        }
    }

    private sealed class NoProcesses : IGameProcessHost
    {
        public Task<IGameProcess> StartAsync(GameProcessStartInfo startInfo, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IGameProcess?> TryReattachAsync(Guid sessionId, string? trackingMethod, string? installDirectory, CancellationToken cancellationToken = default) =>
            Task.FromResult<IGameProcess?>(null);
    }
}
