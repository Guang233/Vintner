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
using Vintner.Core.Settings;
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
              { "tag_name": "GE-Proton11-16", "name": "GE-Proton11-16", "draft": false, "prerelease": false, "body": "Notes",
                "published_at": "2026-11-30T10:00:00Z",
                "assets": [ { "name": "GE-Proton11-16-x86_64.tar.gz", "size": 512,
                              "browser_download_url": "https://github.com/x/y/releases/download/a/GE-Proton11-16-x86_64.tar.gz" } ] },
              { "tag_name": "draft", "draft": true, "prerelease": false, "assets": [] }
            ]
            """);

        var release = Assert.Single(releases);
        Assert.Equal("GE-Proton11-16", release.Tag);
        Assert.Equal("Notes", release.Notes);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero), release.PublishedAt);
        Assert.Equal(512, Assert.Single(release.Assets).Size);
        Assert.Null(release.Assets[0].Sha256);
    }

    [Fact]
    public void Reads_the_sha256_digest_of_assets()
    {
        var releases = GitHubReleaseClient.Parse("""
            [ { "tag_name": "v3.2", "draft": false, "prerelease": false,
                "assets": [ { "name": "dxvk-3.2.tar.gz", "size": 1, "browser_download_url": "https://example.invalid/a",
                              "digest": "sha256:5BFD81CEB423B365B547803D434FD5157DEFEAE51160BBF6657265BC4340586D" },
                            { "name": "other", "size": 1, "browser_download_url": "https://example.invalid/b", "digest": "md5:abc" } ] } ]
            """);

        Assert.Equal("5bfd81ceb423b365b547803d434fd5157defeae51160bbf6657265bc4340586d", releases[0].Assets[0].Sha256);
        Assert.Null(releases[0].Assets[1].Sha256);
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
        services.AddSingleton<UmuSetup>();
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
    public void A_self_updating_latest_directory_counts_as_the_build_it_holds()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        static void Proton(string dir, string? version)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "proton"), string.Empty);
            File.WriteAllText(Path.Combine(dir, RunnerDiscovery.InstalledMarker), string.Empty);
            if (version is not null)
            {
                File.WriteAllText(Path.Combine(dir, "version"), $"1787951532 {version}\n");
            }
        }

        // Tools such as ProtonPlus keep the newest GE-Proton under a name without a number.
        var root = Path.Combine(_temp.Path, "data", "runners", "proton");
        Proton(Path.Combine(root, "GE-Proton10-34"), "GE-Proton10-34");
        Proton(Path.Combine(root, "Proton-GE Latest"), "GE-Proton11-6");
        Runners.Refresh();

        var latest = Runners.Find("proton:managed:Proton-GE Latest")!;
        Assert.Equal("GE-Proton11-6", latest.Version);
        Assert.Equal("GE-Proton", latest.Family);
        Assert.Equal(latest, Runners.DefaultRunner());
        Assert.Equal(latest, Runners.Resolve(RunnerRef.Latest("GE-Proton")));
    }

    [Theory]
    [InlineData("ID=cachyos\nID_LIKE=arch\n", "proton:managed:proton-cachyos-11.0-20260703-slr")]
    [InlineData("ID=arch\n", "proton:managed:GE-Proton11-6")]
    [InlineData(null, "proton:managed:GE-Proton11-6")]
    public void The_automatic_default_is_the_runner_recommended_for_the_system(string? osRelease, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var root = Path.Combine(_temp.Path, "data", "runners", "proton");
        foreach (var name in new[] { "GE-Proton11-6", "proton-cachyos-11.0-20260703-slr" })
        {
            Directory.CreateDirectory(Path.Combine(root, name));
            File.WriteAllText(Path.Combine(root, name, "proton"), string.Empty);
            File.WriteAllText(Path.Combine(root, name, RunnerDiscovery.InstalledMarker), string.Empty);
        }

        var runners = new RunnerService(
            Runners.Paths with { OsRelease = osRelease },
            _services.GetRequiredService<ISettingsService>(),
            _releases,
            NullLogger<RunnerService>.Instance);
        runners.Refresh();

        Assert.Equal(expected, runners.DefaultRunner()?.Id);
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

    /// <summary>A DXVK-like release: <c>dxvk-{version}/x64</c> and <c>x32</c> with the given DLLs.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sources_without_checksum_files_are_verified_with_the_github_digest(bool corrupt)
    {
        var (source, release) = await PublishDxvkAsync("3.2", "d3d11");
        var archive = _downloads.Files[release.Assets[0].DownloadUrl];
        var digest = corrupt ? new string('0', 64) : Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(archive, Ct)));
        release = release with { Assets = [release.Assets[0] with { Sha256 = digest }] };
        var context = new FakeTaskContext();

        var install = _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "default", context);

        if (corrupt)
        {
            var ex = await Assert.ThrowsAsync<RunnerException>(() => install);
            Assert.Equal("Runner.Error.ChecksumMismatch", ex.UserMessage!.Key);
            Runners.Refresh();
            Assert.Empty(Runners.Components);
        }
        else
        {
            await install;
            Assert.Contains(context.Lines, l => l.Contains("sha256 from the release host", StringComparison.Ordinal));
            Assert.Single(Runners.Components);
        }
    }

    private async Task<(RunnerSource Source, ReleaseInfo Release)> PublishDxvkAsync(string version, params string[] dlls)
    {
        var name = $"dxvk-{version}.tar.gz";
        var archive = Path.Combine(_temp.Path, name);
        await using (var file = File.Create(archive))
        await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
        await using (var tar = new TarWriter(gzip))
        {
            foreach (var arch in new[] { "x64", "x32" })
            {
                foreach (var dll in dlls)
                {
                    var content = System.Text.Encoding.UTF8.GetBytes($"{version} {arch} {dll}");
                    await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, $"dxvk-{version}/{arch}/{dll}.dll") { DataStream = new MemoryStream(content) }, Ct);
                }
            }
        }

        var asset = new ReleaseAsset(name, new Uri($"https://example.invalid/{name}"), 0);
        _downloads.Files[asset.DownloadUrl] = archive;
        return (RunnerSources.All.Single(s => s.Id == "dxvk"), new ReleaseInfo { Tag = "v" + version, Assets = [asset] });
    }

    private async Task<InstalledComponent> InstallDxvkAsync(string version, params string[] dlls)
    {
        var (source, release) = await PublishDxvkAsync(version, dlls);
        await _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "default", new FakeTaskContext());
        return Runners.Components.Single(c => c.Version == version);
    }

    [Fact]
    public async Task Umu_runtime_is_prepared_once_before_the_first_proton_launch()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var (source, release) = await PublishGeProtonAsync();
        await _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "x86_64", new FakeTaskContext());
        var proton = Assert.Single(Runners.Runners);
        await File.WriteAllTextAsync(Path.Combine(proton.Path, "toolmanifest.vdf"), "\"manifest\"\n{\n  \"require_tool_appid\" \"4183110\"\n}\n", Ct);

        // umu already installed (a recording stand-in): only the runtime is missing.
        var umuDir = Path.Combine(_temp.Path, "data", "tools", "umu");
        Directory.CreateDirectory(umuDir);
        var calls = Path.Combine(_temp.Path, "umu-calls.log");
        await File.WriteAllTextAsync(Path.Combine(umuDir, "umu-run"),
            $"#!/bin/sh\nprintf '%s %s %s\\n' \"$UMU_NO_PROTON\" \"$PROTONPATH\" \"$*\" >> '{calls}'\necho 'INFO: Using steamrt4'\n", Ct);
        File.SetUnixFileMode(Path.Combine(umuDir, "umu-run"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Runners.Refresh();
        var umu = _services.GetRequiredService<UmuSetup>();
        Assert.Equal("4183110", UmuSetup.RequiredRuntime(proton.Path));
        Assert.True(umu.IsNeeded(proton));

        var task = umu.Enqueue(proton);
        Assert.Same(task, umu.Enqueue(proton)); // a second click joins the running preparation
        await SucceedsAsync(task);

        Assert.Equal($"1 {proton.Path} true", (await File.ReadAllTextAsync(calls, Ct)).Trim());
        Assert.Contains("INFO: Using steamrt4", task.GetLogSnapshot());
        Assert.False(umu.IsNeeded(proton));
        Assert.True(File.Exists(Path.Combine(_temp.Path, "data", "tools", "umu-runtime", "4183110.ready")));
    }

    private static async Task SucceedsAsync(BackgroundTask task)
    {
        var state = await task.Completion;
        Assert.True(state == BackgroundTaskState.Succeeded, $"{state}: {task.Error}\n{string.Join('\n', task.GetLogSnapshot())}");
    }

    /// <summary>A managed Wine runner whose <c>wine</c> only records its arguments.</summary>
    private void AddFakeWine()
    {
        var bin = Path.Combine(_temp.Path, "data", "runners", "wine", "wine-test", "bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "wine"), "#!/bin/sh\nprintf '%s\\n' \"$*\" >> \"$WINEPREFIX/calls.log\"\n");
        File.WriteAllText(Path.Combine(bin, "wineserver"), "#!/bin/sh\nexit 0\n");
        File.WriteAllText(Path.Combine(bin, "..", RunnerDiscovery.InstalledMarker), "{}");
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (var script in Directory.GetFiles(bin))
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Runners.Refresh();
    }

    [Fact]
    public async Task Downloads_components_next_to_runners()
    {
        var (source, release) = await PublishDxvkAsync("9.9", "d3d11", "dxgi");

        var path = await _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "default", new FakeTaskContext());

        Assert.Equal(Path.Combine(_temp.Path, "data", "components", "dxvk", "dxvk-9.9"), path);
        var component = Assert.Single(Runners.Components);
        Assert.Equal(ComponentKind.Dxvk, component.Kind);
        Assert.Equal("9.9", component.Version);
        Assert.Equal("DXVK 9.9", component.DisplayName);
        Assert.Empty(Runners.Runners);
        Assert.True(Runners.IsInstalled(source, release, "default"));

        await Runners.DeleteComponentAsync(component);
        Assert.Empty(Runners.Components);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task A_template_of_the_users_sets_the_locale_and_adds_its_variables_to_the_prefix()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        AddFakeWine();
        var prefix = await Prefixes.CreateSharedAsync("Wine games", RunnerRef.Default, Ct);
        Directory.CreateDirectory(Path.Combine(prefix.Path, "drive_c", "windows"));
        prefix.Settings = prefix.Settings with { Environment = new() { ["DXVK_HUD"] = "fps", ["WINEDLLOVERRIDES"] = "old=n" } };
        await _services.GetRequiredService<IPrefixRepository>().UpdateAsync(prefix, Ct);
        var template = new PrefixTemplate(
            "user-0a1b2c3d", "ko_KR.UTF-8", FontReplacementSet.None, [], "Korean", new Dictionary<string, string> { ["WINEDLLOVERRIDES"] = "d3dx9_43=n,b" });

        var task = Prefixes.ApplyTemplate(prefix, template);
        Assert.Equal("Korean", task.Title.Arguments!["template"]);
        await SucceedsAsync(task);

        var stored = (await Prefixes.GetAsync(prefix.Id, Ct))!;
        Assert.Equal("user-0a1b2c3d", stored.TemplateId);
        Assert.Equal("ko_KR.UTF-8", stored.Settings.Locale);
        Assert.Equal("d3dx9_43=n,b", stored.Settings.Environment!["WINEDLLOVERRIDES"]); // the template's value wins
        Assert.Equal("fps", stored.Settings.Environment["DXVK_HUD"]); // and the others stay
        Assert.Contains(task.GetLogSnapshot(), l => l.Contains("WINEDLLOVERRIDES=d3dx9_43=n,b", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Installs_switches_and_removes_dxvk_in_a_wine_prefix()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        AddFakeWine();
        var newer = await InstallDxvkAsync("9.9", "d3d11", "dxgi", "d3d8");
        var older = await InstallDxvkAsync("9.8", "d3d11", "dxgi");
        var prefix = await Prefixes.CreateSharedAsync("Wine games", RunnerRef.Default, Ct);
        var windows = Path.Combine(prefix.Path, "drive_c", "windows");
        Directory.CreateDirectory(Path.Combine(windows, "system32"));
        Directory.CreateDirectory(Path.Combine(windows, "syswow64"));
        var log = Path.Combine(prefix.Path, "calls.log");

        await SucceedsAsync(Prefixes.SetComponent(prefix, ComponentKind.Dxvk, newer));

        Assert.Equal("9.9 x64 d3d8", await File.ReadAllTextAsync(Path.Combine(windows, "system32", "d3d8.dll"), Ct));
        Assert.Equal("9.9 x32 d3d11", await File.ReadAllTextAsync(Path.Combine(windows, "syswow64", "d3d11.dll"), Ct));
        var reg = await File.ReadAllTextAsync(Path.Combine(prefix.Path, "drive_c", "vintner", "components.reg"), Ct);
        Assert.Contains(@"[HKEY_CURRENT_USER\Software\Wine\DllOverrides]", reg, StringComparison.Ordinal);
        Assert.Contains("\"d3d8\"=\"native\"", reg, StringComparison.Ordinal);
        Assert.Contains(@"regedit /S C:\vintner\components.reg", await File.ReadAllTextAsync(log, Ct), StringComparison.Ordinal);
        var recorded = Assert.Single((await Prefixes.GetAsync(prefix.Id, Ct))!.Components);
        Assert.Equal("9.9", recorded.Version);
        Assert.Equal(["d3d11", "d3d8", "dxgi"], recorded.Overrides);
        Assert.Equal(6, recorded.Files.Count);

        // Downgrading drops d3d8: its files and override go, and Wine restores its own DLL.
        File.Delete(log);
        prefix = (await Prefixes.GetAsync(prefix.Id, Ct))!;
        await SucceedsAsync(Prefixes.SetComponent(prefix, ComponentKind.Dxvk, older));
        Assert.False(File.Exists(Path.Combine(windows, "system32", "d3d8.dll")));
        Assert.Equal("9.8 x64 d3d11", await File.ReadAllTextAsync(Path.Combine(windows, "system32", "d3d11.dll"), Ct));
        reg = await File.ReadAllTextAsync(Path.Combine(prefix.Path, "drive_c", "vintner", "components.reg"), Ct);
        Assert.Contains("\"d3d8\"=-", reg, StringComparison.Ordinal);
        Assert.Contains("wineboot -u", await File.ReadAllTextAsync(log, Ct), StringComparison.Ordinal);
        Assert.Equal("9.8", Assert.Single((await Prefixes.GetAsync(prefix.Id, Ct))!.Components).Version);

        prefix = (await Prefixes.GetAsync(prefix.Id, Ct))!;
        await SucceedsAsync(Prefixes.SetComponent(prefix, ComponentKind.Dxvk, null));
        Assert.Empty(Directory.GetFiles(Path.Combine(windows, "system32")));
        Assert.Contains("\"dxgi\"=-", await File.ReadAllTextAsync(Path.Combine(prefix.Path, "drive_c", "vintner", "components.reg"), Ct), StringComparison.Ordinal);
        Assert.Empty((await Prefixes.GetAsync(prefix.Id, Ct))!.Components);
    }

    /// <summary>A game in a Proton prefix with saves, and a fake Wine that creates prefixes.</summary>
    private async Task<(Game Game, Prefix Proton, RunnerRef Wine)> AddProtonGameAsync(string wineScript = "mkdir -p \"$WINEPREFIX/drive_c/users/$(id -un)\"")
    {
        var (source, release) = await PublishGeProtonAsync();
        await _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "x86_64", new FakeTaskContext());
        AddFakeWine();
        Runners.Refresh();
        var wine = Runners.Runners.Single(r => r.Type == RunnerType.Wine);
        await File.WriteAllTextAsync(wine.Executable, $"#!/bin/sh\n{wineScript}\necho \"$WINEDLLOVERRIDES $*\" >> \"$WINEPREFIX/calls.log\"\n", Ct);
        var game = await Library.AddAsync(
            new AddGameRequest { Title = "Eustia", Kind = GameKind.Translated, InstallDirectory = _temp.Path, MainExecutable = "game.exe" }, Ct);
        var proton = await Prefixes.EnsureForGameAsync(game, Ct);
        Assert.Equal(RunnerType.Proton, proton.RunnerType);
        proton.Settings = proton.Settings with { Locale = "zh_CN.UTF-8" };
        await Prefixes.UpdateAsync(proton, Ct);
        Write(proton, "steamuser/AppData/Roaming/Game/save1.dat", "proton 1");
        Write(proton, "steamuser/AppData/Local/Temp/junk.tmp", "junk");
        return ((await Library.GetAsync(game.Id, Ct))!, proton, RunnerRef.Exact(wine.Id));
    }

    private static string Write(Prefix prefix, string file, string text, DateTime? time = null)
    {
        var path = Path.Combine(prefix.Path, "drive_c", "users", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        if (time is { } at)
        {
            File.SetLastWriteTimeUtc(path, at);
        }

        return path;
    }

    [Fact]
    public async Task Moving_to_wine_creates_a_prefix_with_the_saves_and_moving_back_uses_the_old_one()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (game, proton, wine) = await AddProtonGameAsync();
        Assert.True(Prefixes.NeedsOtherPrefix(proton, wine));
        Assert.False(Prefixes.NeedsOtherPrefix(proton, RunnerRef.Default));

        await SucceedsAsync(Prefixes.MoveToRunner(game, proton, wine));

        game = (await Library.GetAsync(game.Id, Ct))!;
        var moved = (await Prefixes.GetAsync(game.PrefixId!.Value, Ct))!;
        Assert.NotEqual(proton.Id, moved.Id);
        Assert.Equal(RunnerType.Wine, moved.RunnerType);
        Assert.Equal(wine.ToString(), moved.RunnerRef);
        Assert.Equal("zh_CN.UTF-8", moved.Settings.Locale);
        var user = Path.Combine(moved.Path, "drive_c", "users", Environment.UserName);
        Assert.Equal("proton 1", await File.ReadAllTextAsync(Path.Combine(user, "AppData", "Roaming", "Game", "save1.dat"), Ct));
        Assert.False(File.Exists(Path.Combine(user, "AppData", "Local", "Temp", "junk.tmp")));
        Assert.Contains("wineboot -u", await File.ReadAllTextAsync(Path.Combine(moved.Path, "calls.log"), Ct), StringComparison.Ordinal);
        Assert.True(Directory.Exists(proton.Path));

        // "Default" is the default Wine there, not a wish for Proton.
        Assert.False(Prefixes.NeedsOtherPrefix(moved, RunnerRef.Default));
        await Prefixes.SetRunnerAsync(moved, RunnerRef.Default, Ct);

        // Played on in Wine: the newer save goes back, the one it replaces is kept.
        var newer = DateTime.UtcNow.AddHours(1);
        Write(moved, $"{Environment.UserName}/AppData/Roaming/Game/save1.dat", "wine 1", newer);
        Write(moved, $"{Environment.UserName}/AppData/Roaming/Game/save2.dat", "wine 2", newer);
        var keep = Write(proton, "steamuser/AppData/Roaming/Game/config.ini", "proton config", newer.AddHours(1));
        Write(moved, $"{Environment.UserName}/AppData/Roaming/Game/config.ini", "wine config", newer);
        await SucceedsAsync(Prefixes.MoveToRunner(game, moved, RunnerRef.Latest("GE-Proton")));

        Assert.Equal(proton.Id, (await Library.GetAsync(game.Id, Ct))!.PrefixId);
        var saves = Path.GetDirectoryName(keep)!;
        Assert.Equal("wine 1", await File.ReadAllTextAsync(Path.Combine(saves, "save1.dat"), Ct));
        Assert.Equal("wine 2", await File.ReadAllTextAsync(Path.Combine(saves, "save2.dat"), Ct));
        Assert.Equal("proton config", await File.ReadAllTextAsync(keep, Ct));
        var replaced = Assert.Single(Directory.GetFiles(Path.Combine(proton.Path, PrefixUserFiles.ReplacedFolder), "*", SearchOption.AllDirectories));
        Assert.Equal("proton 1", await File.ReadAllTextAsync(replaced, Ct));
        Assert.Equal(2, (await Prefixes.GetAllAsync(Ct)).Count);
    }

    [Fact]
    public async Task A_move_that_fails_leaves_the_game_where_it_was()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (game, proton, wine) = await AddProtonGameAsync("exit 1");

        var task = Prefixes.MoveToRunner(game, proton, wine);

        Assert.Equal(BackgroundTaskState.Failed, await task.Completion);
        Assert.Equal(proton.Id, (await Library.GetAsync(game.Id, Ct))!.PrefixId);
        Assert.Equal(proton.Id, Assert.Single(await Prefixes.GetAllAsync(Ct)).Id);
        Assert.Equal([proton.Path], Directory.GetDirectories(Prefixes.PrefixRoot));
    }

    [Fact]
    public async Task Files_of_a_shared_prefix_stay_there()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (game, _, wine) = await AddProtonGameAsync();
        var shared = await Prefixes.CreateSharedAsync("Shared", RunnerRef.Latest("GE-Proton"), Ct);
        Write(shared, "steamuser/AppData/Roaming/Other/save.dat", "another game");
        await Prefixes.AssignAsync(game, shared.Id, Ct);

        await SucceedsAsync(Prefixes.MoveToRunner(game, shared, wine));

        var moved = (await Prefixes.GetAsync((await Library.GetAsync(game.Id, Ct))!.PrefixId!.Value, Ct))!;
        Assert.Equal(RunnerType.Wine, moved.RunnerType);
        Assert.False(Directory.Exists(Path.Combine(moved.Path, "drive_c", "users", Environment.UserName, "AppData")));
    }

    [Fact]
    public void Documents_linked_to_the_home_directory_only_gain_files()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Wine links folders on Linux only.");
        var from = new Prefix { Path = Path.Combine(_temp.Path, "from") };
        var to = new Prefix { Path = Path.Combine(_temp.Path, "to") };
        var home = Directory.CreateDirectory(Path.Combine(_temp.Path, "home")).FullName;
        File.WriteAllText(Path.Combine(home, "mine.txt"), "mine");
        File.SetLastWriteTimeUtc(Path.Combine(home, "mine.txt"), DateTime.UtcNow.AddYears(-1));
        Write(from, "steamuser/Documents/mine.txt", "the game's");
        Write(from, "steamuser/Documents/Game/save.dat", "save");
        var user = Directory.CreateDirectory(Path.Combine(to.Path, "drive_c", "users", Environment.UserName)).FullName;
        Directory.CreateSymbolicLink(Path.Combine(user, "Documents"), home);

        var result = PrefixUserFiles.Copy(from.Path, to.Path, DateTimeOffset.UtcNow, cancellationToken: Ct);

        Assert.Equal(new UserFilesResult(1, 0, 1, null), result);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(home, "mine.txt")));
        Assert.Equal("save", File.ReadAllText(Path.Combine(home, "Game", "save.dat")));

        // Back again: the game's folder is known, the user's other documents stay out of the prefix.
        File.WriteAllText(Path.Combine(home, "Game", "save2.dat"), "later");
        Directory.CreateDirectory(Path.Combine(home, "Private"));
        File.WriteAllText(Path.Combine(home, "Private", "letter.txt"), "private");
        result = PrefixUserFiles.Copy(to.Path, from.Path, DateTimeOffset.UtcNow, cancellationToken: Ct);

        var documents = Path.Combine(from.Path, "drive_c", "users", "steamuser", "Documents");
        Assert.Equal(1, result.Copied);
        Assert.Equal("later", File.ReadAllText(Path.Combine(documents, "Game", "save2.dat")));
        Assert.False(Directory.Exists(Path.Combine(documents, "Private")));
    }

    [Fact]
    public void Wine_only_asks_about_mono_and_gecko_it_does_not_have()
    {
        var root = Path.Combine(_temp.Path, "wine-x");
        var runner = RunnerWith(RunnerType.Wine, root);
        Directory.CreateDirectory(Path.Combine(root, "share", "wine", "mono", "wine-mono-11"));
        Directory.CreateDirectory(Path.Combine(root, "share", "wine", "gecko", "wine-gecko-2"));

        Assert.Null(WineAddons.Overrides(runner));
        Assert.Null(WineAddons.Overrides(RunnerWith(RunnerType.Proton, Path.Combine(_temp.Path, "none"))));
        Assert.SkipWhen(Directory.Exists("/usr/share/wine/mono") || Directory.Exists("/opt/wine/mono"), "Mono is installed system-wide.");
        Directory.Delete(Path.Combine(root, "share", "wine", "mono"), recursive: true);
        Assert.Equal("mscoree=", WineAddons.Overrides(runner));
    }

    private static Runner RunnerWith(RunnerType type, string root) => new()
    {
        Id = "x",
        Type = type,
        Family = "x",
        DisplayName = "x",
        Version = "1",
        Path = root,
        Origin = RunnerOrigin.Managed,
        Executable = Path.Combine(root, "bin", "wine"),
        WineBinary = Path.Combine(root, "bin", "wine"),
    };

    [Fact]
    public async Task Proton_prefixes_do_not_take_components()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (source, release) = await PublishGeProtonAsync();
        await _services.GetRequiredService<RunnerInstaller>().InstallAsync(source, release, "x86_64", new FakeTaskContext());
        var dxvk = await InstallDxvkAsync("9.9", "d3d11");
        var prefix = await Prefixes.CreateSharedAsync("Proton games", RunnerRef.Default, Ct);

        var task = Prefixes.SetComponent(prefix, ComponentKind.Dxvk, dxvk);

        Assert.Equal(BackgroundTaskState.Failed, await task.Completion);
        Assert.Equal("Prefix.Error.ComponentsWineOnly", Assert.IsType<RunnerException>(task.Error).UserMessage!.Key);
    }

    [Theory]
    [InlineData(1, 1)] // the restart finishes the setup
    [InlineData(2, 2)] // its second part asks for another one
    [InlineData(99, 3)] // an entry that keeps coming back
    [InlineData(0, 0)]
    public async Task An_installer_that_needs_a_restart_gets_one(int needed, int expected)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        AddFakeWine();
        var wine = Path.Combine(_temp.Path, "data", "runners", "wine", "wine-test", "bin", "wine");
        // The installer registers its second part; each "wineboot -r" uses up one restart.
        await File.WriteAllTextAsync(wine, $$"""
            #!/bin/sh
            echo "$*" >> "$WINEPREFIX/calls.log"
            key='[Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce] 1797909556'
            done=$(grep -c 'wineboot -r' "$WINEPREFIX/calls.log")
            printf '%s\n' "$key" > "$WINEPREFIX/system.reg"
            if [ "$done" -lt {{needed}} ]; then printf '%s\n' '"Setup"="C:\\part2.exe"' >> "$WINEPREFIX/system.reg"; fi
            exit 194
            """.Replace("exit 194", "case \"$*\" in *setup.exe*) exit 194;; esac", StringComparison.Ordinal), Ct);
        var prefix = await Prefixes.CreateSharedAsync("Installer", RunnerRef.Default, Ct);
        Directory.CreateDirectory(Path.Combine(prefix.Path, "drive_c", "windows"));
        var installer = Path.Combine(_temp.Path, "setup.exe");
        await File.WriteAllTextAsync(installer, "MZ", Ct);
        var context = new FakeTaskContext();

        Assert.Equal(194, await Prefixes.RunInstallerAsync(prefix, installer, context));

        var calls = await File.ReadAllLinesAsync(Path.Combine(prefix.Path, "calls.log"), Ct);
        Assert.Equal(expected, calls.Count(c => c == "wineboot -r"));
        Assert.Equal(expected, context.Lines.Count(l => l.StartsWith("Waiting for a restart: RunOnce \"Setup\"", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_disc_appears_as_a_free_drive_until_it_is_ejected()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes are Linux-only.");
        AddFakeWine();
        var wine = Path.Combine(_temp.Path, "data", "runners", "wine", "wine-test", "bin", "wine");
        await File.WriteAllTextAsync(wine, "#!/bin/sh\necho \"$*\" >> \"$WINEPREFIX/calls.log\"\n", Ct);
        var prefix = await Prefixes.CreateSharedAsync("Installer", RunnerRef.Default, Ct);
        Directory.CreateDirectory(Path.Combine(prefix.Path, "drive_c", "windows"));
        await File.WriteAllTextAsync(Path.Combine(prefix.Path, "system.reg"), string.Empty, Ct);
        var devices = Directory.CreateDirectory(Path.Combine(prefix.Path, "dosdevices")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(devices, "d:"), _temp.Path); // the user's own drive
        var disc = Directory.CreateDirectory(Path.Combine(_temp.Path, "disc")).FullName;

        Assert.Equal("e:", await Prefixes.InsertDiscAsync(prefix, disc, "SAKURA", new FakeTaskContext()));
        Assert.Equal(disc, new DirectoryInfo(Path.Combine(devices, "e:")).LinkTarget);
        Assert.Equal("SAKURA\n", await File.ReadAllTextAsync(Path.Combine(disc, ".windows-label"), Ct));

        await Prefixes.EjectDiscAsync(prefix, "e:", new FakeTaskContext());
        Assert.Equal(["d:"], Directory.EnumerateFileSystemEntries(devices).Select(Path.GetFileName));
        Assert.True(Directory.Exists(disc));
        var calls = await File.ReadAllLinesAsync(Path.Combine(prefix.Path, "calls.log"), Ct);
        Assert.Contains(@"reg add HKLM\Software\Wine\Drives /v e: /d cdrom /f", calls);
        Assert.Contains(@"reg delete HKLM\Software\Wine\Drives /v e: /f", calls);
    }

    private void AddRunner(string name, string? source = null, string? tag = null, string variant = "x86_64", string? version = null)
    {
        var dir = Path.Combine(_temp.Path, "data", "runners", "proton", name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "proton"), "x");
        File.WriteAllText(
            Path.Combine(dir, RunnerDiscovery.InstalledMarker),
            source is null ? string.Empty : $$"""{"Source":"{{source}}","Tag":"{{tag}}","Variant":"{{variant}}","Asset":"a","InstalledAt":"2026-12-01T00:00:00+00:00"}""");
        if (version is not null)
        {
            File.WriteAllText(Path.Combine(dir, "version"), $"1 {version}\n");
        }
    }

    private static ReleaseInfo Release(string tag, params string[] assets) => new()
    {
        Tag = tag,
        Assets = [.. assets.Select(a => new ReleaseAsset(a, new Uri("https://example.invalid/" + a), 1))],
    };

    private RunnerUpdateService Updates() =>
        new(Runners, _services.GetRequiredService<ISettingsService>(), TimeProvider.System, NullLogger<RunnerUpdateService>.Instance);

    private RunnerRemovalService Removal() =>
        new(Runners, Prefixes, Library, _services.GetRequiredService<ISettingsService>(), NullLogger<RunnerRemovalService>.Instance);

    [Fact]
    public async Task Newer_builds_of_installed_runners_are_found_and_announced_once()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        AddRunner("GE-Proton10-34");
        AddRunner("Proton-GE Latest", version: "GE-Proton11-6");
        AddRunner("proton-cachyos-11.0-20261204-slr-x86_64", "proton-cachyos", "cachyos-11.0-20261204-slr");
        // A fork whose version file names the build it is based on.
        AddRunner("we-proton-ge11-14-36", "we-proton", "we-proton-ge11-14-36", version: "GE-Proton11-14");
        _releases.ByRepository["GloriousEggroll/proton-ge-custom"] =
        [
            Release("GE-Proton11-9", "GE-Proton11-9-x86_64.tar.gz"),
            Release("GE-Proton11-19", "GE-Proton11-19-aarch64.tar.gz", "GE-Proton11-19-x86_64.tar.gz"),
            Release("GE-Proton11-20", "GE-Proton11-20-aarch64.tar.gz"), // not uploaded for this CPU yet
        ];
        _releases.ByRepository["CachyOS/proton-cachyos"] = [Release("cachyos-11.0-20261204-slr", "proton-cachyos-11.0-20261204-slr-x86_64.tar.xz")];
        _releases.ByRepository["SHORiN-KiWATA/we-proton"] = [Release("we-proton-ge11-14-36", "we-proton-ge11-14-36.tar.xz")];
        using var updates = Updates();

        Assert.Null(await updates.CheckAsync(Ct));

        var update = Assert.Single(updates.Updates);
        Assert.Equal("GE-Proton11-19", update.Release.Tag);
        Assert.Equal("GE-Proton11-6", update.Installed);
        Assert.DoesNotContain("Kron4ek/Wine-Builds", _releases.Asked); // nothing of it is installed
        Assert.Single(await updates.TakeUnannouncedAsync());
        Assert.Empty(await updates.TakeUnannouncedAsync());

        // Installing it ends the notice without another check.
        AddRunner("GE-Proton11-19-x86_64", "ge-proton", "GE-Proton11-19");
        Runners.Refresh();
        Assert.Empty(updates.Updates);
    }

    [Fact]
    public async Task One_project_that_cannot_be_asked_does_not_hide_the_others()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        AddRunner("GE-Proton11-6");
        AddRunner("dwproton-11.0-11");
        _releases.Failing.Add("GloriousEggroll/proton-ge-custom");
        _releases.ByRepository["dawn-winery/dwproton-mirror"] = [Release("dwproton-11.0-20", "dwproton-11.0-20-x86_64.tar.xz")];
        using var updates = Updates();

        Assert.IsType<HttpRequestException>(await updates.CheckAsync(Ct));
        Assert.Equal("dwproton-11.0-20", Assert.Single(updates.Updates).Release.Tag);
    }

    [Fact]
    public async Task Removing_a_runner_moves_its_users_to_another_build()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        AddRunner("GE-Proton11-6");
        AddRunner("GE-Proton11-19");
        Runners.Refresh();
        var old = Runners.Find("proton:managed:GE-Proton11-6")!;
        var prefix = await Prefixes.CreateSharedAsync("Pinned", RunnerRef.Exact(old.Id), Ct);
        await Runners.SetDefaultAsync(RunnerRef.Exact(old.Id));

        var usage = await Removal().UsageAsync(old, Ct);
        Assert.True(usage.IsDefault);
        Assert.Equal("Pinned", Assert.Single(usage.Prefixes).Name);
        await Removal().DeleteAsync(old, Ct);

        Assert.False(Directory.Exists(old.Path));
        prefix = (await Prefixes.GetAsync(prefix.Id, Ct))!;
        Assert.Equal("latest:GE-Proton", prefix.RunnerRef);
        Assert.Equal("proton:managed:GE-Proton11-19", Prefixes.BuildContext(prefix).Runner.Id);
        Assert.Equal("proton:managed:GE-Proton11-19", Runners.DefaultRunner()!.Id);
    }

    [Fact]
    public async Task Only_superseded_downloads_nobody_chose_are_offered_for_clean_up()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        AddRunner("GE-Proton11-6", "ge-proton", "GE-Proton11-6");
        AddRunner("GE-Proton11-9", "ge-proton", "GE-Proton11-9");
        AddRunner("GE-Proton11-19", "ge-proton", "GE-Proton11-19");
        AddRunner("dwproton-11.0-11", "dw-proton", "dwproton-11.0-11");
        Runners.Refresh();
        await Prefixes.CreateSharedAsync("Pinned", RunnerRef.Exact("proton:managed:GE-Proton11-9"), Ct);

        var old = Assert.Single(await Removal().FindOldAsync(Ct));

        Assert.Equal("GE-Proton11-6", old.Name);
        Assert.True(RunnerRemovalService.SizeOf(old.Path) > 0);
        await Removal().DeleteAsync(old, Ct);
        Assert.Empty(await Removal().FindOldAsync(Ct));
    }

    private sealed class FakeReleases : IReleaseClient
    {
        public Dictionary<string, IReadOnlyList<ReleaseInfo>> ByRepository { get; } = [];

        public HashSet<string> Failing { get; } = [];

        public List<string> Asked { get; } = [];

        public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(string repository, CancellationToken cancellationToken = default)
        {
            Asked.Add(repository);
            return Failing.Contains(repository)
                ? Task.FromException<IReadOnlyList<ReleaseInfo>>(new HttpRequestException("offline"))
                : Task.FromResult(ByRepository.GetValueOrDefault(repository) ?? []);
        }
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
