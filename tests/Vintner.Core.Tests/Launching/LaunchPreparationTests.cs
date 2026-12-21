using System.Buffers.Binary;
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

    /// <summary>A PE32 header with the given sections and DllCharacteristics (enough for <see cref="PackedExecutable"/>).</summary>
    private static byte[] Pe(ushort dllCharacteristics, params string[] sections)
    {
        var bytes = new byte[0x400];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3C), 0x40);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x40), 0x00004550);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x44), 0x14C);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x46), (ushort)sections.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x54), 0xE0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x58), 0x10B);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x58 + 70), dllCharacteristics);
        for (var i = 0; i < sections.Length; i++)
        {
            System.Text.Encoding.ASCII.GetBytes(sections[i]).CopyTo(bytes, 0x58 + 0xE0 + (i * 40));
        }

        return bytes;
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
        File.WriteAllBytes(exe, Pe(0x8140, ".text"));
        var compat = Path.Combine(_root, "prefixes", "新しいゲーム");

        var (plan, warnings) = LaunchPreparation.Prepare(Plan(exe, new() { ["STEAM_COMPAT_DATA_PATH"] = compat }), null);

        Assert.True(Directory.Exists(compat));
        Assert.Equal(exe, plan.Command[2]); // not packed: unchanged
        Assert.Empty(warnings);
    }

    [Fact]
    public void Enigma_executables_are_fixed_in_place_and_keep_their_name()
    {
        // Kirikiri reads SenrenBankaCHS.cf, named after the executable: a renamed copy fails.
        var exe = Path.Combine(_root, "SenrenBankaCHS.exe");
        File.WriteAllBytes(exe, Pe(0x8140, ".text", ".rdata", ".enigma1", ".enigma2"));
        var modified = new DateTime(2018, 2, 24, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(exe, modified);
        Assert.True(PackedExecutable.NeedsFix(exe));

        var (plan, warnings) = LaunchPreparation.Prepare(Plan(exe, new() { ["WINEPREFIX"] = Path.Combine(_root, "pfx") }), null);

        Assert.Empty(warnings);
        Assert.Equal(["/opt/proton/proton", "waitforexitandrun", exe, "-window"], plan.Command);
        Assert.Equal(0x8100, BinaryPrimitives.ReadUInt16LittleEndian(File.ReadAllBytes(exe).AsSpan(0x58 + 70)));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(exe));
        var backup = PackedExecutable.BackupPath(exe);
        Assert.Equal(0x8140, BinaryPrimitives.ReadUInt16LittleEndian(File.ReadAllBytes(backup).AsSpan(0x58 + 70)));
        Assert.Contains(plan.Notes, n => n.StartsWith("Executable: " + exe, StringComparison.Ordinal) && n.Contains(backup, StringComparison.Ordinal));

        // Fixed once: the next start changes nothing.
        Assert.False(PackedExecutable.NeedsFix(exe));
        var (again, _) = LaunchPreparation.Prepare(Plan(exe, new()), null);
        Assert.DoesNotContain(again.Notes, n => n.StartsWith("Executable:", StringComparison.Ordinal));
    }

    [Fact]
    public void The_copy_earlier_versions_started_is_removed_and_the_original_starts()
    {
        var exe = Path.Combine(_root, "BGI-CHS.exe");
        File.WriteAllBytes(exe, Pe(0x8140, ".text", ".enigma1"));
        var copy = PackedExecutable.LegacyCopyPath(exe);
        File.WriteAllBytes(copy, Pe(0x8100, ".text", ".enigma1"));

        var (plan, _) = LaunchPreparation.Prepare(Plan(copy, new()), null);

        Assert.Equal(exe, plan.ExecutablePath);
        Assert.Equal(exe, plan.Command[2]);
        Assert.False(File.Exists(copy));
        Assert.False(PackedExecutable.NeedsFix(exe));
        Assert.False(PackedExecutable.NeedsFix(copy));
    }

    [Fact]
    public void The_games_own_proxy_dlls_load_instead_of_wines()
    {
        var exe = Path.Combine(_root, "SenrenBankaCHS.exe");
        File.WriteAllBytes(exe, Pe(0, ".text"));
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
        File.WriteAllBytes(exe, Pe(0, ".text"));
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

    [Theory]
    [InlineData((ushort)0x8100, ".enigma1")]
    [InlineData((ushort)0x8140, ".text")]
    public void Only_relocatable_enigma_executables_are_fixed(ushort flags, string section)
    {
        var exe = Path.Combine(_root, "game.exe");
        File.WriteAllBytes(exe, Pe(flags, ".text", section));
        Assert.False(PackedExecutable.NeedsFix(exe));
        Assert.False(PackedExecutable.NeedsFix(Path.Combine(_root, "missing.exe")));
    }

    [Fact]
    public void A_missing_locale_is_reported_before_the_start()
    {
        var exe = Path.Combine(_root, "game.exe");
        File.WriteAllBytes(exe, Pe(0, ".text"));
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

    [Theory]
    [InlineData("GE-Proton10-34", true)]
    [InlineData("proton-cachyos-10.0-20250601-slr", true)]
    [InlineData("GE-Proton11-6", false)]
    [InlineData("Proton-GE Latest", false)]
    public void Enigma_games_on_wine_before_11_are_warned_about(string build, bool warned)
    {
        var exe = Path.Combine(_root, "SenrenBankaCHS.exe");
        File.WriteAllBytes(exe, Pe(0, ".text", ".enigma1"));

        var (plan, warnings) = LaunchPreparation.Prepare(Plan(exe, []) with { RunnerBuild = build }, null);

        Assert.Equal(warned, warnings.Any(w => w.Key == "Launch.Warning.PackedFilesNeedNewerRunner"));
        var finding = LaunchLogAnalyzer.Analyze(string.Join('\n', plan.Notes)).SingleOrDefault(f => f.Kind == LaunchFindingKind.PackedFilesNeedNewerRunner);
        Assert.Equal(warned, finding is not null);
        if (finding is not null)
        {
            Assert.Equal(exe, finding.Message.Arguments!["path"]);
            Assert.Equal(build, finding.Message.Arguments!["runner"]);
        }

        // Other games are not concerned.
        File.WriteAllBytes(exe, Pe(0, ".text"));
        Assert.Empty(LaunchPreparation.Prepare(Plan(exe, []) with { RunnerBuild = build }, null).Warnings);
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
}
