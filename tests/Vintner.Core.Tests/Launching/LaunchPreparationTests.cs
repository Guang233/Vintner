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
    public void Enigma_executables_run_from_a_copy_wine_does_not_relocate()
    {
        var exe = Path.Combine(_root, "BGI-CHS.exe");
        File.WriteAllBytes(exe, Pe(0x8140, ".text", ".rdata", ".enigma1", ".enigma2"));
        File.SetLastWriteTimeUtc(exe, new DateTime(2019, 5, 11, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(PackedExecutable.NeedsFixedCopy(exe));

        var (plan, _) = LaunchPreparation.Prepare(Plan(exe, new() { ["WINEPREFIX"] = Path.Combine(_root, "pfx") }), null);

        var copy = Path.Combine(_root, "BGI-CHS.vintner.exe");
        Assert.Equal(["/opt/proton/proton", "waitforexitandrun", copy, "-window"], plan.Command);
        Assert.Equal(0x8100, BinaryPrimitives.ReadUInt16LittleEndian(File.ReadAllBytes(copy).AsSpan(0x58 + 70)));
        Assert.Equal(0x8140, BinaryPrimitives.ReadUInt16LittleEndian(File.ReadAllBytes(exe).AsSpan(0x58 + 70))); // original untouched
        Assert.Contains(plan.Notes, n => n.StartsWith("Executable: " + copy, StringComparison.Ordinal));
        Assert.False(PackedExecutable.NeedsFixedCopy(copy));

        // Reused while the original is unchanged, rewritten when it changes.
        File.SetLastAccessTimeUtc(copy, DateTime.UtcNow);
        var written = File.GetLastWriteTimeUtc(copy);
        Assert.Equal(copy, PackedExecutable.EnsureFixedCopy(exe));
        Assert.Equal(written, File.GetLastWriteTimeUtc(copy));
        File.WriteAllBytes(exe, [.. Pe(0x8140, ".text", ".enigma1"), 1, 2, 3]);
        PackedExecutable.EnsureFixedCopy(exe);
        Assert.Equal(new FileInfo(exe).Length, new FileInfo(copy).Length);
    }

    [Theory]
    [InlineData((ushort)0x8100, ".enigma1")]
    [InlineData((ushort)0x8140, ".text")]
    public void Only_relocatable_enigma_executables_are_copied(ushort flags, string section)
    {
        var exe = Path.Combine(_root, "game.exe");
        File.WriteAllBytes(exe, Pe(flags, ".text", section));
        Assert.False(PackedExecutable.NeedsFixedCopy(exe));
        Assert.False(PackedExecutable.NeedsFixedCopy(Path.Combine(_root, "missing.exe")));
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
