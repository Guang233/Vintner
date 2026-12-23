using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Net;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Steam;

namespace Vintner.Core.Tests.Runners;

public class RunnerVersionTests
{
    [Theory]
    [InlineData("GE-Proton9-20", "GE-Proton10-3")]
    [InlineData("GE-Proton10-3", "GE-Proton10-34")]
    [InlineData("proton-cachyos-10.0-20250601-slr-x86_64", "proton-cachyos-11.0-20261015-slr-x86_64")]
    [InlineData("wine-11.9-amd64", "wine-11.23-amd64")]
    [InlineData("Proton 8.0", "Proton 9.0 (Beta)")]
    public void Orders_by_numeric_segments(string older, string newer)
    {
        Assert.True(RunnerVersion.Compare(older, newer) < 0);
        Assert.True(RunnerVersion.Compare(newer, older) > 0);
    }

    [Theory]
    [InlineData(RunnerType.Proton, "GE-Proton10-34", "GE-Proton")]
    [InlineData(RunnerType.Proton, "proton-cachyos-11.0-20261015-slr-x86_64_v3", "Proton-CachyOS")]
    [InlineData(RunnerType.Proton, "Proton 9.0", "Valve-Proton")]
    [InlineData(RunnerType.Proton, "Proton - Experimental", "Valve-Proton")]
    [InlineData(RunnerType.Proton, "dwproton-10.0-24", "DW-Proton")]
    [InlineData(RunnerType.Proton, "dwproton-11.0-18-x86_64", "DW-Proton")]
    [InlineData(RunnerType.Proton, "proton-wineland-11.0-20261211-hf1-x86_64_v3", "Proton-Wineland")]
    [InlineData(RunnerType.Proton, "proton-cachyos-wineland-11.0-20260713.5-slr-x86_64", "Proton-Wineland")]
    [InlineData(RunnerType.Proton, "proton-EM-10.0-37-HDR", "Proton-EM")]
    [InlineData(RunnerType.Proton, "proton-rtsp-11.0-20260609-4", "Proton-RTSP")]
    [InlineData(RunnerType.Proton, "GE-Proton10-33-rtsp24-1", "Proton-RTSP")]
    [InlineData(RunnerType.Proton, "Anime-Proton11-8", "Proton-Anime")]
    [InlineData(RunnerType.Proton, "we-proton-ge11-14-34", "WE-Proton")]
    [InlineData(RunnerType.Proton, "Proton-HEVC-11.0-2-r1", "Proton-HEVC")]
    [InlineData(RunnerType.Wine, "wine-proton-11.0-3-amd64", "Wine-Proton")]
    [InlineData(RunnerType.Wine, "wine-11.23-staging-tkg-amd64", "Wine-tkg")]
    [InlineData(RunnerType.Wine, "wine-11.23-amd64", "Wine")]
    public void Detects_family(RunnerType type, string name, string family)
    {
        Assert.Equal(family, RunnerVersion.DetectFamily(type, name));
    }
}

public sealed class RunnerBuildNameTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vintner-proton-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("1787951532 GE-Proton11-6\n", "GE-Proton11-6")]
    [InlineData("1700000000 proton-9.0-4", "proton-9.0-4")]
    [InlineData("1784681208 cachyos-11.0-20260703-slr\n", "cachyos-11.0-20260703-slr")]
    [InlineData("garbage", null)]
    [InlineData("", null)]
    public void Reads_the_build_from_the_version_file(string content, string? build)
    {
        File.WriteAllText(Path.Combine(_dir, "version"), content);
        Assert.Equal(build, RunnerDiscovery.ReadBuildName(_dir));
    }

    [Fact]
    public void Without_a_version_file_there_is_no_build_name() => Assert.Null(RunnerDiscovery.ReadBuildName(_dir));
}

public class RunnerRefTests
{
    [Theory]
    [InlineData(null, "default")]
    [InlineData("", "default")]
    [InlineData("default", "default")]
    [InlineData("exact:proton:managed:GE-Proton10-34", "exact:proton:managed:GE-Proton10-34")]
    [InlineData("latest:GE-Proton", "latest:GE-Proton")]
    [InlineData("nonsense", "default")]
    public void Round_trips(string? text, string expected)
    {
        Assert.Equal(expected, RunnerRef.Parse(text).ToString());
    }
}

public class KeyValuesTests
{
    [Fact]
    public void Parses_nested_sections_comments_and_escapes()
    {
        var vdf = KeyValues.Parse("""
            // comment
            "libraryfolders"
            {
                "0"
                {
                    "path"   "/home/u/.local/share/Steam"
                    "label"  "say \"hi\""
                }
                "1" { "path" "/mnt/games/SteamLibrary" [$LINUX] }
                unquoted value
            }
            """);

        var folders = vdf["LibraryFolders"]!;
        Assert.Equal("/home/u/.local/share/Steam", folders["0"]!.GetString("path"));
        Assert.Equal("say \"hi\"", folders["0"]!.GetString("label"));
        Assert.Equal("/mnt/games/SteamLibrary", folders["1"]!.GetString("PATH"));
        Assert.Equal("value", folders.GetString("unquoted"));
    }

    [Theory]
    [InlineData("\"a\" {")]
    [InlineData("\"a\" \"b")]
    [InlineData("}")]
    public void Rejects_malformed_text(string text)
    {
        Assert.Throws<FormatException>(() => KeyValues.Parse(text));
    }
}

public sealed class RunnerDiscoveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vintner-runners-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Dir(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Touch(string path, string content = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void Finds_managed_steam_system_and_custom_runners()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var managed = Dir("data", "runners");
        Touch(Path.Combine(managed, "proton", "GE-Proton11-16", "proton"));
        Touch(Path.Combine(managed, "proton", "GE-Proton11-16", RunnerDiscovery.InstalledMarker));
        Touch(Path.Combine(managed, "proton", "half-installed", "proton")); // no marker: ignored
        Touch(Path.Combine(managed, "wine", "wine-11.23-amd64", "bin", "wine"));
        Touch(Path.Combine(managed, "wine", "wine-11.23-amd64", RunnerDiscovery.InstalledMarker));

        var steam = Dir("home", ".local", "share", "Steam");
        Dir("home", ".local", "share", "Steam", "steamapps");
        Touch(Path.Combine(steam, "compatibilitytools.d", "GE-Proton10-34", "proton"));
        Touch(Path.Combine(steam, "compatibilitytools.d", "GE-Proton10-34", "files", "bin", "wineserver"));
        Touch(Path.Combine(steam, "compatibilitytools.d", "GE-Proton10-34", "compatibilitytool.vdf"), """
            "compatibilitytools" { "compat_tools" { "GE-Proton10-34" { "install_path" "." "display_name" "GE-Proton 10-34" } } }
            """);
        Directory.CreateSymbolicLink(Path.Combine(steam, "compatibilitytools.d", "Proton-GE Latest"), Path.Combine(steam, "compatibilitytools.d", "GE-Proton10-34"));
        Dir("home", ".local", "share", "Steam", "compatibilitytools.d", "SteamTinkerLaunch"); // not Proton

        var library = Dir("mnt", "SteamLibrary");
        Touch(Path.Combine(library, "steamapps", "common", "Proton 9.0 (Beta)", "proton"));
        Touch(Path.Combine(library, "steamapps", "common", "Some Game", "game.exe"));
        Touch(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders" { "0" { "path" "{{steam}}" } "1" { "path" "{{library}}" } }
            """);

        var system = Dir("usr", "share", "steam", "compatibilitytools.d");
        Touch(Path.Combine(system, "proton-cachyos", "proton"));

        var custom = Dir("opt", "my-wine");
        Touch(Path.Combine(custom, "bin", "wine"));

        var runners = RunnerDiscovery.Discover(new RunnerDiscoveryOptions
        {
            ManagedRoots = [managed],
            SteamRoots = SteamLocator.FindRoots([steam, Path.Combine(_root, "nope")]),
            SystemCompatibilityToolDirectories = [system],
            CustomPaths = [custom],
            SystemWine = "/usr/bin/wine",
        });

        Assert.Equal(
            [
                "proton:managed:GE-Proton11-16",
                "wine:managed:wine-11.23-amd64",
                "proton:steam:GE-Proton10-34",
                "proton:steam:Proton 9.0 (Beta)",
                "proton:system:proton-cachyos",
                "wine:custom:my-wine",
                RunnerDiscovery.SystemWineId,
            ],
            runners.Select(r => r.Id));
        var ge = runners.Single(r => r.Id == "proton:steam:GE-Proton10-34");
        Assert.Equal("GE-Proton 10-34", ge.DisplayName);
        Assert.Equal("GE-Proton", ge.Family);
        Assert.EndsWith(Path.Combine("files", "bin", "wineserver"), ge.WineServer, StringComparison.Ordinal);
        Assert.Equal("Valve-Proton", runners.Single(r => r.Id.Contains("Proton 9.0", StringComparison.Ordinal)).Family);
    }
}

public class RunnerSourcesTests
{
    private static ReleaseInfo Release(string tag, params string[] assets) => new()
    {
        Tag = tag,
        Assets = assets.Select(a => new ReleaseAsset(a, new Uri("https://example.invalid/" + a), 1)).ToList(),
    };

    [Fact]
    public void Built_in_sources_load()
    {
        Assert.Contains(RunnerSources.All, s => s.Id == "ge-proton" && s.Type == RunnerType.Proton);
        Assert.Contains(RunnerSources.All, s => s.Id == "kron4ek-wine" && s.Type == RunnerType.Wine);
        Assert.All(RunnerSources.All, s => Assert.NotEmpty(s.Variants));
    }

    [Fact]
    public void Ge_proton_matches_old_and_new_asset_names_and_sidecar_checksums()
    {
        var ge = RunnerSources.All.Single(s => s.Id == "ge-proton");
        var current = Release("GE-Proton11-16", "GE-Proton11-16-aarch64.tar.gz", "GE-Proton11-16-x86_64.sha512sum", "GE-Proton11-16-x86_64.tar.gz");
        var old = Release("GE-Proton10-21", "GE-Proton10-21.sha512sum", "GE-Proton10-21.tar.gz", "GE-Proton10-21.tar.zst");

        var asset = ge.FindAsset(current, "x86_64")!;
        Assert.Equal("GE-Proton11-16-x86_64.tar.gz", asset.Name);
        Assert.Equal("GE-Proton11-16-x86_64.sha512sum", ge.FindChecksumAsset(current, asset)!.Name);
        var oldAsset = ge.FindAsset(old, "x86_64")!;
        Assert.Equal("GE-Proton10-21.tar.gz", oldAsset.Name);
        Assert.Equal("GE-Proton10-21.sha512sum", ge.FindChecksumAsset(old, oldAsset)!.Name);
    }

    [Fact]
    public void Cachyos_lists_only_stable_releases_and_recommends_v3_when_supported()
    {
        var cachy = RunnerSources.All.Single(s => s.Id == "proton-cachyos");
        Assert.False(cachy.Matches(Release("cachyos-11.0-20261201-nightly")));
        var stable = Release(
            "cachyos-11.0-20261015-slr",
            "proton-cachyos-11.0-20261015-slr-x86_64.tar.xz",
            "proton-cachyos-11.0-20261015-slr-x86_64_v3.tar.xz",
            "proton-cachyos-11.0-20261015-slr-x86_64_v3.sha512sum");
        Assert.True(cachy.Matches(stable));

        Assert.Equal("x86_64_v3", cachy.RecommendedVariant(supportsX86V3: true)!.Id);
        Assert.Equal("x86_64", cachy.RecommendedVariant(supportsX86V3: false)!.Id);
        Assert.Equal("proton-cachyos-11.0-20261015-slr-x86_64.tar.xz", cachy.FindAsset(stable, "x86_64")!.Name);
        Assert.Equal("proton-cachyos-11.0-20261015-slr-x86_64_v3.tar.xz", cachy.FindAsset(stable, "x86_64_v3")!.Name);
    }

    [Fact]
    public void Kron4ek_sources_split_wine_and_wine_proton_tags()
    {
        var wine = RunnerSources.All.Single(s => s.Id == "kron4ek-wine");
        var proton = RunnerSources.All.Single(s => s.Id == "kron4ek-wine-proton");
        var release = Release("11.23", "sha256sums.txt", "wine-11.23-amd64-wow64.tar.xz", "wine-11.23-amd64.tar.xz", "wine-11.23-staging-amd64.tar.xz");

        Assert.True(wine.Matches(release));
        Assert.False(proton.Matches(release));
        Assert.True(proton.Matches(Release("proton-11.0-3")));
        Assert.Equal("wine-11.23-amd64.tar.xz", wine.FindAsset(release, "amd64")!.Name);
        Assert.Equal("wine-11.23-amd64-wow64.tar.xz", wine.FindAsset(release, "amd64-wow64")!.Name);
        Assert.Equal("sha256sums.txt", wine.FindChecksumAsset(release, wine.FindAsset(release, "amd64")!)!.Name);
    }

    /// <summary>Asset names copied from each project's latest release (December 2026) and, where they changed, an older one.</summary>
    [Theory]
    [InlineData("dw-proton", "x86_64", "dwproton-11.0-18", "dwproton-11.0-18-x86_64.tar.xz", "dwproton-11.0-18-x86_64.sha512sum",
        "dwproton-11.0-18-x86_64.sha512sum|dwproton-11.0-18-x86_64.tar.xz|dwproton-11.0-18-x86_64.tar.xz.torrent")]
    [InlineData("proton-wineland", "x86_64_v3", "wineland-11.0-20261211-hf1", "proton-wineland-11.0-20261211-hf1-x86_64_v3.tar.xz",
        "proton-wineland-11.0-20261211-hf1-x86_64_v3.sha512sum",
        "proton-wineland-11.0-20261211-hf1-x86_64.sha512sum|proton-wineland-11.0-20261211-hf1-x86_64.tar.xz|proton-wineland-11.0-20261211-hf1-x86_64_v3.sha512sum|proton-wineland-11.0-20261211-hf1-x86_64_v3.tar.xz|proton-wineland-11.0-20261211-hf1-x86_64_wow64.sha512sum|proton-wineland-11.0-20261211-hf1-x86_64_wow64.tar.xz")]
    [InlineData("proton-wineland", "x86_64", "wineland-11.0-20261211-hf1", "proton-wineland-11.0-20261211-hf1-x86_64.tar.xz",
        "proton-wineland-11.0-20261211-hf1-x86_64.sha512sum",
        "proton-wineland-11.0-20261211-hf1-x86_64.sha512sum|proton-wineland-11.0-20261211-hf1-x86_64.tar.xz|proton-wineland-11.0-20261211-hf1-x86_64_v3.tar.xz|proton-wineland-11.0-20261211-hf1-x86_64_wow64.tar.xz")]
    [InlineData("proton-wineland", "x86_64_wow64", "cachyos-wineland-11.0-20260713.5-slr", "proton-cachyos-wineland-11.0-20260713.5-slr-x86_64-wow64.tar.xz",
        "proton-cachyos-wineland-11.0-20260713.5-slr-x86_64-wow64.sha512sum",
        "proton-cachyos-wineland-11.0-20260713.5-slr-x86_64-wow64.sha512sum|proton-cachyos-wineland-11.0-20260713.5-slr-x86_64-wow64.tar.xz|proton-cachyos-wineland-11.0-20260713.5-slr-x86_64.tar.xz|proton-cachyos-wineland-11.0-20260713.5-slr-x86_64_v3.tar.xz")]
    [InlineData("proton-em", "x86_64", "EM-10.0-37-HDR", "proton-EM-10.0-37-HDR.tar.xz", "proton-EM-10.0-37-HDR.sha256sum",
        "proton-EM-10.0-37-HDR.sha256sum|proton-EM-10.0-37-HDR.tar.xz")]
    [InlineData("proton-rtsp", "x86_64", "proton-rtsp-11.0-20260609-4", "proton-rtsp-11.0-20260609-4.tar.gz", "proton-rtsp-11.0-20260609-4.tar.gz.sha512sum",
        "proton-rtsp-11.0-20260609-4.tar.gz|proton-rtsp-11.0-20260609-4.tar.gz.sha512sum")]
    [InlineData("proton-rtsp", "x86_64", "GE-Proton10-33-rtsp24-1", "GE-Proton10-33-rtsp24-1.tar.gz", "GE-Proton10-33-rtsp24-1.sha512sum",
        "GE-Proton10-33-rtsp24-1.sha512sum|GE-Proton10-33-rtsp24-1.tar.gz|SHA256SUMS")]
    [InlineData("proton-anime", "x86_64", "Anime-Proton11-8", "Anime-Proton11-8.tar.gz", "Anime-Proton11-8.sha512sum",
        "Anime-Proton11-8-arm64.sha512sum|Anime-Proton11-8-arm64.tar.gz|Anime-Proton11-8.sha512sum|Anime-Proton11-8.tar.gz")]
    [InlineData("we-proton", "x86_64", "we-proton-ge11-14-34", "we-proton-ge11-14-34.tar.xz", "we-proton-ge11-14-34.sha512sum",
        "we-proton-ge11-14-34-source.tar.xz|we-proton-ge11-14-34.sha512sum|we-proton-ge11-14-34.tar.xz")]
    [InlineData("proton-hevc", "x86_64", "Proton-HEVC-11.0-2-r1", "Proton-HEVC-11.0-2-r1.tar.gz", "SHA256SUMS",
        "build-manifest.json|packaging-source.tar.gz|piper-source-and-notices.tar.gz|Proton-HEVC-11.0-2-r1.tar.gz|SHA256SUMS|source-snapshot.tar.gz|wine-mono-11.2.0-src.tar.xz")]
    public void Proton_forks_match_the_published_archives(string id, string variant, string tag, string archive, string checksum, string assets)
    {
        var source = RunnerSources.All.Single(s => s.Id == id);
        var release = Release(tag, assets.Split('|'));

        Assert.Equal(RunnerType.Proton, source.Type);
        Assert.True(source.Matches(release));
        var asset = source.FindAsset(release, variant);
        Assert.Equal(archive, asset?.Name);
        Assert.Equal(checksum, source.FindChecksumAsset(release, asset!)?.Name);
        Assert.Equal(source.Family, RunnerVersion.DetectFamily(RunnerType.Proton, RunnerSource.ArchiveStem(archive)));
    }

    [Fact]
    public void Wineland_recommends_v3_and_source_ids_are_unique()
    {
        var wineland = RunnerSources.All.Single(s => s.Id == "proton-wineland");
        Assert.Equal("x86_64_v3", wineland.RecommendedVariant(supportsX86V3: true)!.Id);
        Assert.Equal("x86_64", wineland.RecommendedVariant(supportsX86V3: false)!.Id);
        Assert.All(RunnerSources.All, s => Assert.Single(RunnerSources.All, o => o.Id == s.Id));
    }

    [Fact]
    public void Component_sources_match_the_published_archives()
    {
        var dxvk = RunnerSources.All.Single(s => s.Component == ComponentKind.Dxvk);
        var release = Release("v3.1.1", "dxvk-3.1.1.tar.gz", "dxvk-native-3.1.1-steamrt-sniper.tar.gz");
        Assert.True(dxvk.Matches(release));
        Assert.Equal("dxvk-3.1.1.tar.gz", dxvk.FindAsset(release, "default")!.Name);
        Assert.Null(dxvk.FindChecksumAsset(release, release.Assets[0]));

        var vkd3d = RunnerSources.All.Single(s => s.Component == ComponentKind.Vkd3dProton);
        Assert.Equal("vkd3d-proton-3.2.tar.zst", vkd3d.FindAsset(Release("v3.2", "vkd3d-proton-3.2.tar.zst"), "default")!.Name);

        var nvapi = RunnerSources.All.Single(s => s.Component == ComponentKind.DxvkNvapi);
        Assert.Equal("dxvk-nvapi-v0.9.3.tar.gz", nvapi.FindAsset(Release("v0.9.3", "dxvk-nvapi-v0.9.3.tar.gz"), "default")!.Name);
        Assert.All(RunnerSources.All.Where(s => s.Component is not null), s => Assert.Equal(RunnerType.Wine, s.Type));
    }

    [Fact]
    public void Finds_checksums_in_list_and_sidecar_formats()
    {
        var hash = new string('a', 64);
        var other = new string('b', 64);
        Assert.Equal(hash, RunnerSources.FindChecksum($"{other}  wine-1.tar.xz\n{hash} *./wine-2.tar.xz\n", "wine-2.tar.xz"));
        Assert.Equal(hash, RunnerSources.FindChecksum(hash.ToUpperInvariant() + "\n", "anything.tar.gz"));
        Assert.Null(RunnerSources.FindChecksum($"{other}  wine-1.tar.xz\n{hash}  wine-3.tar.xz", "wine-2.tar.xz"));
    }
}

public class RunnerCommandTests
{
    private static readonly Runner Ge = new()
    {
        Id = "proton:managed:GE-Proton11-16",
        Type = RunnerType.Proton,
        Family = "GE-Proton",
        DisplayName = "GE-Proton11-16",
        Version = "GE-Proton11-16",
        Path = "/data/runners/proton/GE-Proton11-16",
        Origin = RunnerOrigin.Managed,
        Executable = "/data/runners/proton/GE-Proton11-16/proton",
        WineBinary = "/data/runners/proton/GE-Proton11-16/files/bin/wine",
        WineServer = "/data/runners/proton/GE-Proton11-16/files/bin/wineserver",
    };

    private static readonly Runner Wine = new()
    {
        Id = "wine:managed:wine-11.23-amd64",
        Type = RunnerType.Wine,
        Family = "Wine",
        DisplayName = "wine-11.23-amd64",
        Version = "wine-11.23-amd64",
        Path = "/data/runners/wine/wine-11.23-amd64",
        Origin = RunnerOrigin.Managed,
        Executable = "/data/runners/wine/wine-11.23-amd64/bin/wine",
        WineBinary = "/data/runners/wine/wine-11.23-amd64/bin/wine",
        WineServer = "/data/runners/wine/wine-11.23-amd64/bin/wineserver",
    };

    private static RunnerLaunchContext Context(Runner runner, string? umu) => new()
    {
        Runner = runner,
        Prefix = new Prefix { Name = "Game", Path = "/data/prefixes/Game", RunnerType = runner.Type },
        UmuPath = umu,
        SteamRoot = "/home/u/.local/share/Steam",
    };

    [Fact]
    public void Proton_through_umu()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var (command, env) = RunnerCommand.Run(Context(Ge, "/usr/bin/umu-run"), "/games/g/Game.exe", ["-w"]);

        Assert.Equal(["/usr/bin/umu-run", "/games/g/Game.exe", "-w"], command);
        Assert.Equal("/data/prefixes/Game", env["WINEPREFIX"]);
        Assert.Equal(Ge.Path, env["PROTONPATH"]);
        Assert.Equal("umu-default", env["GAMEID"]);
        Assert.Equal("waitforexitandrun", env["PROTON_VERB"]);
    }

    [Fact]
    public void Proton_directly_when_umu_is_unavailable()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var context = Context(Ge, null);
        var (command, env) = RunnerCommand.Run(context, "/games/g/Game.exe", []);

        Assert.Equal([Ge.Executable, "waitforexitandrun", "/games/g/Game.exe"], command);
        Assert.Equal("/data/prefixes/Game", env["STEAM_COMPAT_DATA_PATH"]);
        Assert.Equal("/home/u/.local/share/Steam", env["STEAM_COMPAT_CLIENT_INSTALL_PATH"]);
        Assert.Equal("0", env["SteamAppId"]); // protonfixes crashes without a game id
        Assert.Equal("/data/prefixes/Game/pfx", RunnerCommand.RealPrefix(context));
    }

    [Fact]
    public void Wine_sets_prefix_and_wineserver()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var (command, env) = RunnerCommand.Run(Context(Wine, "/usr/bin/umu-run"), "/games/g/Game.exe", []);

        Assert.Equal([Wine.Executable, "/games/g/Game.exe"], command);
        Assert.Equal("/data/prefixes/Game", env["WINEPREFIX"]);
        Assert.Equal(Wine.WineServer, env["WINESERVER"]);
        Assert.Equal("-all", env["WINEDEBUG"]);
        Assert.False(env.ContainsKey("DXVK_ENABLE_NVAPI"));

        var context = Context(Wine, null);
        context.Prefix.Components.Add(new PrefixComponent { Kind = ComponentKind.DxvkNvapi, Version = "0.9.3" });
        Assert.Equal("1", RunnerCommand.Run(context, "/games/g/Game.exe", []).Environment["DXVK_ENABLE_NVAPI"]);
    }

    [Fact]
    public void Winetricks_uses_umu_or_the_runner_binaries()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var (umuCommand, _) = RunnerCommand.Winetricks(Context(Ge, "/usr/bin/umu-run"), null, ["vcrun2022"]);
        Assert.Equal(["/usr/bin/umu-run", "winetricks", "-q", "vcrun2022"], umuCommand);

        var (command, env) = RunnerCommand.Winetricks(Context(Ge, null), "/usr/bin/winetricks", ["d3dx9", "quartz"]);
        Assert.Equal(["/usr/bin/winetricks", "-q", "d3dx9", "quartz"], command);
        Assert.Equal("/data/prefixes/Game/pfx", env["WINEPREFIX"]);
        Assert.Equal(Ge.WineBinary, env["WINE"]);
        Assert.Equal(Ge.WineServer, env["WINESERVER"]);
    }

    [Fact]
    public void Plan_for_translated_game_combines_runner_wrappers_locale_and_user_settings()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var game = new Game
        {
            Title = "VN",
            Kind = GameKind.Translated,
            InstallDirectory = "/games/vn",
            Settings = new LaunchSettings { Locale = "ja_JP.UTF-8", GameMode = true, MangoHud = true },
        };
        var profile = new LaunchProfile { GameId = game.Id, Executable = "vn.exe", IsDefault = true, Arguments = "-window" };
        game.LaunchProfiles.Add(profile);
        var context = Context(Ge, "/usr/bin/umu-run") with { Notes = ["Runner: GE"] };
        context.Prefix.Settings = new LaunchSettings { Environment = new() { ["PROTON_LOG"] = "1", ["GAMEID"] = "umu-1234" } };

        var plan = LaunchPlanBuilder.Build(
            game, profile, new LaunchSettings { CommandTemplate = "DXVK_HUD=fps %command% -lang=ja" }, isWindows: false,
            _ => true, _ => true, context, name => "/usr/bin/" + name);

        Assert.Equal(
            ["/usr/bin/gamemoderun", "/usr/bin/mangohud", "/usr/bin/umu-run", "/games/vn/vn.exe", "-window", "-lang=ja"],
            plan.Command);
        Assert.Equal("ja_JP.UTF-8", plan.EnvironmentSet["LANG"]);
        Assert.Equal("ja_JP.UTF-8", plan.EnvironmentSet["LC_ALL"]);
        Assert.Equal("ja_JP.UTF-8", plan.EnvironmentSet["HOST_LC_ALL"]); // Proton drops LC_ALL without it
        Assert.Equal("umu-1234", plan.EnvironmentSet["GAMEID"]); // the prefix layer overrides the generated value
        Assert.Equal("fps", plan.EnvironmentSet["DXVK_HUD"]);
        Assert.Equal(LaunchLayer.Runner, plan.Sources["env:PROTONPATH"]);
        Assert.Equal(LaunchLayer.Prefix, plan.Sources["env:PROTON_LOG"]);
        Assert.Equal(LaunchLayer.Game, plan.Sources["env:LANG"]);
        Assert.True(plan.UsesRunner);
        Assert.Equal(["Runner: GE"], plan.Notes);

        // Wine errors and DXVK's device summary are always logged, to stderr only.
        Assert.Equal(LaunchDiagnostics.DefaultWineDebug, plan.EnvironmentSet["WINEDEBUG"]);
        Assert.Equal("none", plan.EnvironmentSet["DXVK_LOG_PATH"]);
        Assert.False(plan.Debug);

        // "Not set" is final: no locale from the prefix, none guessed from the program's name.
        context.Prefix.Settings = context.Prefix.Settings with { Locale = "zh_CN.UTF-8" };
        var translated = new LaunchProfile { GameId = game.Id, Executable = "vn_CHS.exe" };
        LaunchPlan WithLocale(string? locale)
        {
            game.Settings = game.Settings with { Locale = locale };
            return LaunchPlanBuilder.Build(game, translated, null, isWindows: false, _ => true, _ => true, context, name => "/usr/bin/" + name);
        }

        Assert.Equal("zh_CN.UTF-8", WithLocale(null).EnvironmentSet["LANG"]);
        Assert.DoesNotContain("LANG", WithLocale(LaunchSettings.NoLocale).EnvironmentSet.Keys);
        context.Prefix.Settings = context.Prefix.Settings with { Locale = null };
        Assert.Equal("zh_CN.UTF-8", WithLocale(null).EnvironmentSet["LANG"]);
        Assert.DoesNotContain("LC_ALL", WithLocale(LaunchSettings.NoLocale).EnvironmentSet.Keys);

        // DLL overrides of the launch options add to the prefix's.
        context.Prefix.Settings = new LaunchSettings { Environment = new() { [GameDlls.Variable] = "winmm=n,b;version=n" } };
        var dlls = LaunchPlanBuilder.Build(
            game, profile, new LaunchSettings { CommandTemplate = "WINEDLLOVERRIDES=version=b %command%" }, isWindows: false, _ => true, _ => true, context, name => "/usr/bin/" + name);
        Assert.Equal("version=b;winmm=n,b", dlls.EnvironmentSet[GameDlls.Variable]);

        // A debug launch logs what PROTON_LOG=1 would; the game's own WINEDEBUG still wins.
        game.Settings = game.Settings with { Environment = new() { ["WINEDEBUG"] = "+relay" } };
        var debug = LaunchPlanBuilder.Build(game, profile, null, isWindows: false, _ => true, _ => true, context, name => "/usr/bin/" + name, debug: true);
        Assert.True(debug.Debug);
        Assert.Equal("+relay", debug.EnvironmentSet["WINEDEBUG"]);
        Assert.Equal("info", debug.EnvironmentSet["DXVK_LOG_LEVEL"]);
        Assert.Equal("warn", debug.EnvironmentSet["VKD3D_DEBUG"]);
        Assert.Contains(debug.Notes, n => n.StartsWith("Debug:", StringComparison.Ordinal));
    }

    [Fact]
    public void Gamescope_wraps_everything_and_missing_wrappers_fail()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var game = new Game
        {
            Title = "G",
            Kind = GameKind.Native,
            InstallDirectory = "/games/g",
            Settings = new LaunchSettings { Gamescope = true, GamescopeArguments = "-W 1920 -H 1080 -f", GameMode = true },
        };
        var profile = new LaunchProfile { GameId = game.Id, Executable = "run.sh", IsDefault = true };

        var plan = LaunchPlanBuilder.Build(game, profile, null, false, _ => true, _ => true, null, name => "/usr/bin/" + name);
        Assert.Equal(["/usr/bin/gamescope", "-W", "1920", "-H", "1080", "-f", "--", "/usr/bin/gamemoderun", "/games/g/run.sh"], plan.Command);

        var ex = Assert.Throws<LaunchException>(() => LaunchPlanBuilder.Build(game, profile, null, false, _ => true, _ => true, null, _ => null));
        Assert.Equal(LaunchError.WrapperNotFound, ex.Error);
    }

    [Fact]
    public void Translated_game_without_runner_context_is_rejected()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only (POSIX paths).");
        var game = new Game { Title = "W", Kind = GameKind.Translated, InstallDirectory = "/g" };
        var profile = new LaunchProfile { GameId = game.Id, Executable = "w.exe", IsDefault = true };

        var ex = Assert.Throws<LaunchException>(() => LaunchPlanBuilder.Build(game, profile, null, false, _ => true, _ => true));
        Assert.Equal(LaunchError.RunnerRequired, ex.Error);
    }
}

public class PrefixLayoutTests
{
    [Fact]
    public void Parses_winetricks_log()
    {
        Assert.Equal(
            ["vcrun2022", "d3dx9", "win10"],
            PrefixLayout.ParseWinetricksLog("vcrun2022\nd3dx9\n# comment\nvcrun2022\nwin10\n\nsome other text\n"));
    }

    [Fact]
    public void Finds_drive_c_in_wine_and_proton_layouts()
    {
        var root = Path.Combine(Path.GetTempPath(), "vintner-pfx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var wine = Path.Combine(root, "wine");
            Directory.CreateDirectory(Path.Combine(wine, "drive_c"));
            var proton = Path.Combine(root, "proton");
            Directory.CreateDirectory(Path.Combine(proton, "pfx", "drive_c"));
            File.WriteAllText(Path.Combine(proton, "pfx", "winetricks.log"), "corefonts\n");
            var empty = Path.Combine(root, "empty");

            Assert.Equal(wine, PrefixLayout.WinePrefix(wine));
            Assert.Equal(Path.Combine(proton, "pfx"), PrefixLayout.WinePrefix(proton));
            Assert.False(PrefixLayout.IsInitialized(empty));
            Assert.Equal(["corefonts"], PrefixLayout.InstalledVerbs(proton));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("サクラノ詩", "サクラノ詩")]
    [InlineData("Fate/stay night: Realta Nua", "Fate_stay night_ Realta Nua")]
    [InlineData("...", "prefix")]
    public void Slug_keeps_readable_names(string title, string expected)
    {
        Assert.Equal(expected, PrefixService.Slug(title));
    }
}

public sealed class ComponentLayoutTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vintner-components-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Component(string name, string dir32, params string[] dlls)
    {
        var path = Path.Combine(_root, name);
        foreach (var arch in new[] { "x64", dir32 })
        {
            Directory.CreateDirectory(Path.Combine(path, arch));
            foreach (var dll in dlls)
            {
                File.WriteAllText(Path.Combine(path, arch, dll + ".dll"), arch);
            }
        }

        File.WriteAllText(Path.Combine(path, "x64", "nvapi64-tests.exe"), "not a dll");
        return path;
    }

    [Fact]
    public void Plans_64_and_32_bit_prefixes()
    {
        var vkd3d = Component("vkd3d-proton-3.2", "x86", "d3d12", "d3d12core");

        var wow64 = ComponentLayout.Plan(vkd3d, is64Bit: true);
        Assert.Equal(
            ["drive_c/windows/system32/d3d12.dll", "drive_c/windows/system32/d3d12core.dll", "drive_c/windows/syswow64/d3d12.dll", "drive_c/windows/syswow64/d3d12core.dll"],
            wow64.Select(f => f.Target));
        Assert.EndsWith(Path.Combine("x86", "d3d12.dll"), wow64[2].Source, StringComparison.Ordinal);
        Assert.Equal(["d3d12", "d3d12core"], ComponentLayout.Overrides(wow64));

        var win32 = ComponentLayout.Plan(vkd3d, is64Bit: false);
        Assert.All(win32, f => Assert.Contains(Path.Combine("x86", ""), f.Source, StringComparison.Ordinal));
        Assert.Equal(["drive_c/windows/system32/d3d12.dll", "drive_c/windows/system32/d3d12core.dll"], win32.Select(f => f.Target));
    }

    [Fact]
    public void Discovers_downloads_with_versions_newest_first()
    {
        var dxvk = Path.Combine(_root, "dxvk");
        Component(Path.Combine("dxvk", "dxvk-3.1.1"), "x32", "d3d11");
        Component(Path.Combine("dxvk", "dxvk-3.2"), "x32", "d3d11");
        var nvapi = Component(Path.Combine("dxvknvapi", "dxvk-nvapi-v0.9.3"), "x32", "nvapi64");
        File.WriteAllText(Path.Combine(nvapi, ComponentLayout.InstalledMarker), """{"Tag":"v0.9.3"}""");
        Directory.CreateDirectory(Path.Combine(dxvk, ".staging-1", "x64"));
        Directory.CreateDirectory(Path.Combine(dxvk, "empty"));

        var found = ComponentLayout.Discover(_root);

        Assert.Equal(["DXVK 3.2", "DXVK 3.1.1", "DXVK-NVAPI 0.9.3"], found.Select(c => c.DisplayName));
    }
}
