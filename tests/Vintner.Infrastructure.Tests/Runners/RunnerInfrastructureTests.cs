using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Processes;
using Vintner.Core.Runners;
using Vintner.Core.Tasks;
using Vintner.Infrastructure.Net;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Tests.Runners;

public sealed class ArchiveExtractorTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Tar_gz_keeps_symlinks_hard_links_and_permissions()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions and symbolic links.");
        var archive = Path.Combine(_temp.Path, "runner.tar.gz");
        await using (var file = File.Create(archive))
        await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
        await using (var tar = new TarWriter(gzip))
        {
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.Directory, "GE-Proton99-1/") { Mode = (UnixFileMode)0b111_101_101 }, Ct);
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, "GE-Proton99-1/proton")
            {
                Mode = (UnixFileMode)0b111_101_101,
                DataStream = new MemoryStream("#!/bin/sh\n"u8.ToArray()),
            }, Ct);
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.SymbolicLink, "GE-Proton99-1/link") { LinkName = "proton" }, Ct);
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.HardLink, "GE-Proton99-1/hard") { LinkName = "GE-Proton99-1/proton" }, Ct);
        }

        var destination = Path.Combine(_temp.Path, "out");
        await new ArchiveExtractor().ExtractAsync(archive, destination, Ct);

        var proton = Path.Combine(destination, "GE-Proton99-1", "proton");
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(proton).HasFlag(UnixFileMode.UserExecute));
        }

        Assert.Equal("proton", new FileInfo(Path.Combine(destination, "GE-Proton99-1", "link")).LinkTarget);
        Assert.Equal("#!/bin/sh\n", await File.ReadAllTextAsync(Path.Combine(destination, "GE-Proton99-1", "hard"), Ct));
    }

    [Fact]
    public async Task Rejects_entries_outside_the_destination()
    {
        var archive = Path.Combine(_temp.Path, "evil.tar");
        await using (var file = File.Create(archive))
        await using (var tar = new TarWriter(file))
        {
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, "../evil") { DataStream = new MemoryStream([1]) }, Ct);
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => new ArchiveExtractor().ExtractAsync(archive, Path.Combine(_temp.Path, "out"), Ct));
        Assert.False(File.Exists(Path.Combine(_temp.Path, "evil")));
    }

    [Fact]
    public async Task Tar_xz_uses_system_tar()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "System tar with xz.");
        var source = Path.Combine(_temp.Path, "src", "wine-1.0-amd64", "bin");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "wine"), "x", Ct);
        var archive = Path.Combine(_temp.Path, "wine.tar.xz");
        using (var tar = Process.Start("tar", ["-cJf", archive, "-C", Path.Combine(_temp.Path, "src"), "wine-1.0-amd64"]))
        {
            await tar.WaitForExitAsync(Ct);
            Assert.SkipWhen(tar.ExitCode != 0, "xz is not installed.");
        }

        await new ArchiveExtractor().ExtractAsync(archive, Path.Combine(_temp.Path, "out"), Ct);

        Assert.True(File.Exists(Path.Combine(_temp.Path, "out", "wine-1.0-amd64", "bin", "wine")));
    }
}

public class GitHubParseTests
{
    [Fact]
    public void Parses_releases_and_skips_drafts()
    {
        var releases = GitHubReleaseClient.Parse("""
            [
              { "tag_name": "GE-Proton11-16", "name": "GE-Proton11-16", "draft": false, "prerelease": false,
                "published_at": "2026-11-30T10:00:00Z",
                "assets": [ { "name": "GE-Proton11-16-x86_64.tar.gz", "size": 512,
                              "browser_download_url": "https://github.com/x/y/releases/download/a/GE-Proton11-16-x86_64.tar.gz" } ] },
              { "tag_name": "draft", "draft": true, "prerelease": false, "assets": [] }
            ]
            """);

        var release = Assert.Single(releases);
        Assert.Equal("GE-Proton11-16", release.Tag);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero), release.PublishedAt);
        Assert.Equal(512, Assert.Single(release.Assets).Size);
    }
}

public sealed class RunnerAndPrefixServiceTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private readonly FakeReleases _releases = new();
    private readonly FakeDownloader _downloads = new();
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RunnerService Runners => _services.GetRequiredService<RunnerService>();

    private PrefixService Prefixes => _services.GetRequiredService<PrefixService>();

    private LibraryService Library => _services.GetRequiredService<LibraryService>();

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.AddSingleton<IReleaseClient>(_releases);
        services.AddSingleton<IFileDownloader>(_downloads);
        services.AddSingleton(new RunnerPaths
        {
            ManagedRoot = Path.Combine(_temp.Path, "data", "runners"),
            ToolsRoot = Path.Combine(_temp.Path, "data", "tools"),
            DownloadsDirectory = Path.Combine(_temp.Path, "cache", "downloads"),
            SearchPath = Path.Combine(_temp.Path, "bin"),
        });
        services.AddSingleton<RunnerService>();
        services.AddSingleton<RunnerInstaller>();
        services.AddSingleton<PrefixService>();
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private async Task<(RunnerSource Source, ReleaseInfo Release)> PublishGeProtonAsync(bool corruptChecksum = false)
    {
        var archive = Path.Combine(_temp.Path, "GE-Proton99-1-x86_64.tar.gz");
        await using (var file = File.Create(archive))
        await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
        await using (var tar = new TarWriter(gzip))
        {
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.Directory, "GE-Proton99-1/"), Ct);
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, "GE-Proton99-1/proton") { DataStream = new MemoryStream([1]) }, Ct);
        }

        var hash = Convert.ToHexStringLower(SHA512.HashData(await File.ReadAllBytesAsync(archive, Ct)));
        var asset = new ReleaseAsset("GE-Proton99-1-x86_64.tar.gz", new Uri("https://example.invalid/ge.tar.gz"), 0);
        var checksum = new ReleaseAsset("GE-Proton99-1-x86_64.sha512sum", new Uri("https://example.invalid/ge.sha512sum"), 0);
        _downloads.Files[asset.DownloadUrl] = archive;
        _downloads.Strings[checksum.DownloadUrl] = $"{(corruptChecksum ? new string('0', 128) : hash)}  GE-Proton99-1-x86_64.tar.gz\n";
        return (RunnerSources.All.Single(s => s.Id == "ge-proton"), new ReleaseInfo { Tag = "GE-Proton99-1", Assets = [asset, checksum] });
    }

    [Fact]
    public async Task Installs_verified_runner_and_makes_it_the_automatic_default()
    {
        var (source, release) = await PublishGeProtonAsync();

        var path = await _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "x86_64", new FakeTaskContext());

        Assert.Equal(Path.Combine(_temp.Path, "data", "runners", "proton", "GE-Proton99-1"), path);
        Assert.True(File.Exists(Path.Combine(path, RunnerDiscovery.InstalledMarker)));
        var runner = Assert.Single(Runners.Runners);
        Assert.Equal("proton:managed:GE-Proton99-1", runner.Id);
        Assert.Equal(runner, Runners.DefaultRunner());
        Assert.Equal(runner, Runners.Resolve(RunnerRef.Latest("GE-Proton")));
        Assert.True(Runners.IsInstalled(source, release, "x86_64"));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp.Path, "cache", "downloads")));

        await Runners.DeleteAsync(runner);
        Assert.Empty(Runners.Runners);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task Checksum_mismatch_installs_nothing()
    {
        var (source, release) = await PublishGeProtonAsync(corruptChecksum: true);

        var ex = await Assert.ThrowsAsync<RunnerException>(() =>
            _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "x86_64", new FakeTaskContext()));

        Assert.Equal("Runner.Error.ChecksumMismatch", ex.UserMessage!.Key);
        Assert.False(Directory.Exists(Path.Combine(_temp.Path, "data", "runners", "proton", "GE-Proton99-1")));
        Runners.Refresh();
        Assert.Empty(Runners.Runners);
    }

    [Fact]
    public async Task Dedicated_and_shared_prefixes_follow_the_game()
    {
        var game = await Library.AddAsync(new AddGameRequest
        {
            Title = "Some VN",
            Kind = GameKind.Translated,
            InstallDirectory = "/games/vn",
            MainExecutable = "/games/vn/vn.exe",
        }, Ct);

        var dedicated = await Prefixes.EnsureForGameAsync(game, Ct);
        Assert.Equal(Path.Combine(_temp.Path, "data", "prefixes", "Some VN"), dedicated.Path);
        Assert.Equal(game.Id, dedicated.OwnerGameId);
        Assert.Equal(dedicated.Id, (await Library.GetAsync(game.Id, Ct))!.PrefixId);
        Assert.Equal(dedicated.Id, (await Prefixes.EnsureForGameAsync((await Library.GetAsync(game.Id, Ct))!, Ct)).Id);

        var shared = await Prefixes.CreateSharedAsync("Galgames", RunnerRef.Default, Ct);
        await Prefixes.AssignAsync(game, shared.Id, Ct);
        Assert.Equal(shared.Id, (await Library.GetAsync(game.Id, Ct))!.PrefixId);
        Assert.Equal(1, (await Prefixes.CountGamesAsync(Ct))[shared.Id]);
        await Assert.ThrowsAsync<RunnerException>(() => Prefixes.DeleteAsync(shared, deleteFiles: false, Ct));

        await Prefixes.AssignAsync(game, null, Ct);
        Assert.Equal(dedicated.Id, (await Library.GetAsync(game.Id, Ct))!.PrefixId);

        Directory.CreateDirectory(Path.Combine(dedicated.Path, "drive_c"));
        await Prefixes.DeleteDedicatedAsync(game, deleteFiles: true, Ct);
        Assert.False(Directory.Exists(dedicated.Path));
        Assert.Null((await Library.GetAsync(game.Id, Ct))!.PrefixId);
        await Prefixes.DeleteAsync(shared, deleteFiles: true, Ct);
        Assert.Empty(await Prefixes.GetAllAsync(Ct));
    }

    [Fact]
    public async Task Launch_context_requires_an_installed_runner()
    {
        var game = await Library.AddAsync(new AddGameRequest
        {
            Title = "W",
            Kind = GameKind.Translated,
            InstallDirectory = "/games/w",
            MainExecutable = "/games/w/w.exe",
        }, Ct);

        var ex = await Assert.ThrowsAsync<Core.Launching.LaunchException>(() => Prefixes.GetContextAsync(game, Ct));
        Assert.Equal(Core.Launching.LaunchError.NoRunnerInstalled, ex.Error);

        var (source, release) = await PublishGeProtonAsync();
        await _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "x86_64", new FakeTaskContext());
        var context = await Prefixes.GetContextAsync(game, Ct);

        Assert.Equal("proton:managed:GE-Proton99-1", context!.Runner.Id);
        Assert.Null(context.UmuPath); // no umu-run on the test search path
        Assert.Contains(context.Notes, n => n.Contains("without umu", StringComparison.Ordinal));
        Assert.Equal("proton:managed:GE-Proton99-1", (await Prefixes.GetAsync(context.Prefix.Id, Ct))!.LastRunnerId);
    }

    private sealed class FakeReleases : IReleaseClient
    {
        public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(string repository, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReleaseInfo>>([]);
    }

    private sealed class FakeDownloader : IFileDownloader
    {
        public Dictionary<Uri, string> Files { get; } = [];

        public Dictionary<Uri, string> Strings { get; } = [];

        public Task DownloadAsync(Uri url, string destination, IProgress<(long Received, long? Total)>? progress, CancellationToken cancellationToken = default)
        {
            File.Copy(Files[url], destination, overwrite: true);
            return Task.CompletedTask;
        }

        public Task<string> GetStringAsync(Uri url, CancellationToken cancellationToken = default) => Task.FromResult(Strings[url]);
    }
}

internal sealed class FakeTaskContext : ITaskContext
{
    public List<string> Lines { get; } = [];

    public CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public void ReportProgress(double? fraction, LocalizableText? status = null)
    {
    }

    public void Log(string line) => Lines.Add(line);
}
