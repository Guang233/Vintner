using Vintner.Core.Launching;
using Vintner.Core.Platform;

namespace Vintner.Core.Tests.Launching;

public sealed class LaunchPreparationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vintner-prepare-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Locales(params string[] available) : ISystemLocales
    {
        public bool IsAvailable(string locale) => available.Contains(locale, StringComparer.OrdinalIgnoreCase);
    }

    private LaunchPlan Plan(string executable, Dictionary<string, string> environment) => new()
    {
        GameId = Guid.NewGuid(),
        ProfileId = Guid.NewGuid(),
        GameTitle = "VN",
        InstallDirectory = _root,
        ExecutablePath = executable,
        Command = ["/opt/proton/proton", "waitforexitandrun", executable, "-window"],
        WorkingDirectory = _root,
        EnvironmentSet = environment,
        UsesRunner = true,
    };

    [Fact]
    public void Creates_the_prefix_directory_proton_needs()
    {
        var exe = Path.Combine(_root, "game.exe");
        File.WriteAllBytes(exe, [0x4D, 0x5A]);
        var compat = Path.Combine(_root, "prefixes", "新しいゲーム");

        var (plan, warnings) = LaunchPreparation.Prepare(Plan(exe, new() { ["STEAM_COMPAT_DATA_PATH"] = compat }), null);

        Assert.True(Directory.Exists(compat));
        Assert.Equal(exe, plan.Command[2]); // not packed: unchanged
        Assert.Empty(warnings);
    }

    [Fact]
    public void The_games_own_proxy_dlls_load_instead_of_wines()
    {
        var exe = Path.Combine(_root, "SenrenBankaCHS.exe");
        File.WriteAllBytes(exe, [0x4D, 0x5A]);
        File.WriteAllBytes(Path.Combine(_root, "version.dll"), [0]);
        File.WriteAllBytes(Path.Combine(_root, "WINMM.DLL"), [0]);
        File.WriteAllBytes(Path.Combine(_root, "d3d9.dll"), [0]); // DXVK's job: left alone

        var (plan, _) = LaunchPreparation.Prepare(Plan(exe, new()), null);
        Assert.Equal("version,winmm=n,b", plan.EnvironmentSet[GameDlls.Variable]);
        Assert.Contains(plan.Notes, n => n.StartsWith("DLLs:", StringComparison.Ordinal));

        // What the user set for a DLL wins; the rest is added.
        var (user, _) = LaunchPreparation.Prepare(Plan(exe, new() { [GameDlls.Variable] = "winmm=b;dxgi=n" }), null);
        Assert.Equal("winmm=b;dxgi=n;version=n,b", user.EnvironmentSet[GameDlls.Variable]);
        Assert.Null(GameDlls.Merge("version.dll=n", ["version"]));
    }

    [Fact]
    public void Fonts_that_come_with_the_game_are_installed_in_its_prefix()
    {
        // Subahibi's translation: a font.ttf (named SimHei) the readme asks to install.
        var exe = Path.Combine(_root, "BGI.exe");
        File.WriteAllBytes(exe, [0x4D, 0x5A]);
        File.WriteAllBytes(Path.Combine(_root, "font.ttf"), [1, 2, 3]);
        Directory.CreateDirectory(Path.Combine(_root, "Fonts"));
        File.WriteAllBytes(Path.Combine(_root, "Fonts", "extra.otf"), [4]);
        var compat = Path.Combine(_root, "prefix");
        var fonts = Path.Combine(compat, "pfx", "drive_c", "windows", "Fonts");
        var environment = new Dictionary<string, string> { ["WINEPREFIX"] = compat, ["PROTONPATH"] = "/opt/ge-proton" };

        // Not set up yet: said, and done on the next start.
        var (first, _) = LaunchPreparation.Prepare(Plan(exe, environment), null);
        Assert.Contains(first.Notes, n => n.Contains("installed on the next start", StringComparison.Ordinal));

        Directory.CreateDirectory(fonts);
        var (plan, _) = LaunchPreparation.Prepare(Plan(exe, environment), null);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(fonts, "font.ttf")));
        Assert.True(File.Exists(Path.Combine(fonts, "extra.otf")));
        Assert.Contains(plan.Notes, n => n.StartsWith("Fonts:     installed font.ttf, extra.otf", StringComparison.Ordinal));

        // Another game's font.ttf in a shared prefix keeps its place.
        var other = Path.Combine(_root, "other");
        Directory.CreateDirectory(other);
        File.WriteAllBytes(Path.Combine(other, "font.ttf"), [9, 9]);
        var installed = GameFonts.Install([Path.Combine(other, "font.ttf")], fonts);
        Assert.Matches("^font-[0-9a-f]{8}\\.ttf$", Assert.Single(installed));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(fonts, "font.ttf")));
        Assert.Empty(GameFonts.Install([Path.Combine(other, "font.ttf")], fonts));
    }

    [Fact]
    public void A_missing_locale_is_reported_before_the_start()
    {
        var exe = Path.Combine(_root, "game.exe");
        File.WriteAllBytes(exe, [0x4D, 0x5A]);
        var environment = new Dictionary<string, string> { ["LC_ALL"] = "ja_JP.UTF-8" };

        var (plan, warnings) = LaunchPreparation.Prepare(Plan(exe, environment), new Locales("zh_CN.UTF-8"));

        Assert.Equal("Launch.Warning.LocaleMissing", Assert.Single(warnings).Key);
        var finding = Assert.Single(LaunchLogAnalyzer.Analyze(string.Join('\n', plan.Notes)));
        Assert.Equal(LaunchFindingKind.LocaleMissing, finding.Kind);
        Assert.False(finding.IsCrash);
        Assert.Empty(LaunchPreparation.Prepare(Plan(exe, environment), new Locales("ja_JP.UTF-8")).Warnings);

        // umu: the Steam Linux Runtime generates the locale, so there is nothing to warn about.
        environment["PROTONPATH"] = "/opt/ge-proton";
        var (umuPlan, umuWarnings) = LaunchPreparation.Prepare(Plan(exe, environment), new Locales("zh_CN.UTF-8"));
        Assert.Empty(umuWarnings);
        Assert.Contains(umuPlan.Notes, n => n.Contains("Steam Linux Runtime (umu) generates it", StringComparison.Ordinal));
    }
}

public class LocaleGuessTests
{
    [Theory]
    [InlineData("东方非想天则 ～ 追寻特大型人偶之谜", "/games/[th123] 东方非想天则 (汉化版)", "zh_CN.UTF-8")]
    [InlineData("サクラノ詩", "/games/sakura", "ja_JP.UTF-8")]
    [InlineData("Some Game", "/games/Some Game 繁體中文版", "zh_TW.UTF-8")]
    [InlineData("Some Game", "/games/somegame_CHS", "zh_CN.UTF-8")]
    [InlineData("東方紅魔郷", "/games/th06", null)]
    [InlineData("Celeste", "/games/Celeste", null)]
    public void Guesses_only_from_clear_markers(string title, string directory, string? locale) =>
        Assert.Equal(locale, LocaleGuess.For(title, directory));

    [Theory]
    [InlineData("BGI_CHS.exe", "zh_CN.UTF-8")]
    [InlineData("SakuraChs.exe", "zh_CN.UTF-8")]
    [InlineData("SenrenBankaCHS.exe", "zh_CN.UTF-8")]
    [InlineData("game-cht.exe", "zh_TW.UTF-8")]
    [InlineData("Fuchs.exe", null)]
    [InlineData("TechSupport.exe", null)]
    [InlineData(null, null)]
    public void A_translated_program_tells_the_language(string? executable, string? locale) =>
        Assert.Equal(locale, LocaleGuess.For("Some Game", "/games/some", executable));
}
