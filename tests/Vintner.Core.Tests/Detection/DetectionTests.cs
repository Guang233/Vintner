using Vintner.Core.Detection;
using Vintner.Core.Games;

namespace Vintner.Core.Tests.Detection;

/// <summary>Builds minimal executables and directory layouts in a temp folder.</summary>
internal sealed class FakeGameDirectory : IDisposable
{
    public FakeGameDirectory(string name = "My Game")
    {
        Root = Path.Combine(Path.GetTempPath(), "vintner-detect-" + Guid.NewGuid().ToString("N"), name);
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public static byte[] Pe(ushort subsystem = 2, bool is64 = true, int padding = 0)
    {
        var data = new byte[0x200 + padding];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(data, 0x3C);
        "PE\0\0"u8.ToArray().CopyTo(data, 0x80);
        BitConverter.GetBytes((ushort)(is64 ? 0x8664 : 0x14C)).CopyTo(data, 0x84);
        BitConverter.GetBytes((ushort)(is64 ? 0x20B : 0x10B)).CopyTo(data, 0x80 + 24);
        BitConverter.GetBytes(subsystem).CopyTo(data, 0x80 + 24 + 68);
        return data;
    }

    public static byte[] Elf() => [0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public string File(string relative, byte[] content)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, content);
        return path;
    }

    public void Dir(string relative) => Directory.CreateDirectory(Path.Combine(Root, relative));

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(Root)!, recursive: true);
}

public class ExecutableInspectorTests
{
    private static ExecutableInfo Inspect(byte[] data, string extension = ".exe") =>
        ExecutableInspector.Inspect(new MemoryStream(data), extension);

    [Fact]
    public void Detects_pe_bitness_and_subsystem()
    {
        var gui64 = Inspect(FakeGameDirectory.Pe(2, true));
        var console32 = Inspect(FakeGameDirectory.Pe(3, false));

        Assert.Equal(new ExecutableInfo(ExecutableKind.WindowsPe, true, PeSubsystem.Gui), gui64);
        Assert.Equal(new ExecutableInfo(ExecutableKind.WindowsPe, false, PeSubsystem.Console), console32);
    }

    [Fact]
    public void Detects_by_content_not_extension()
    {
        Assert.Equal(ExecutableKind.WindowsPe, Inspect(FakeGameDirectory.Pe(), ".bin").Kind);
        Assert.Equal(ExecutableKind.Elf, Inspect(FakeGameDirectory.Elf(), ".exe").Kind);
        Assert.Equal(ExecutableKind.Unknown, Inspect("hello"u8.ToArray(), ".exe").Kind);
    }

    [Fact]
    public void Detects_scripts_appimages_batches_shortcuts_and_msi()
    {
        var appImage = FakeGameDirectory.Elf();
        appImage[8] = (byte)'A';
        appImage[9] = (byte)'I';
        appImage[10] = 2;

        Assert.Equal(ExecutableKind.Script, Inspect("#!/bin/sh\n"u8.ToArray(), ".sh").Kind);
        Assert.Equal(ExecutableKind.AppImage, Inspect(appImage, ".AppImage").Kind);
        Assert.Equal(ExecutableKind.WindowsBatch, Inspect("@echo off"u8.ToArray(), ".bat").Kind);
        Assert.Equal(ExecutableKind.WindowsShortcut, Inspect([0x4C, 0, 0, 0, 1, 0x14, 2, 0], ".lnk").Kind);
        Assert.Equal(ExecutableKind.WindowsInstaller, Inspect([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0], ".msi").Kind);
    }

    [Fact]
    public void Truncated_pe_is_unknown()
    {
        var data = FakeGameDirectory.Pe()[..0x90];

        Assert.Equal(ExecutableKind.Unknown, Inspect(data).Kind);
    }
}

public class GameTitleGuesserTests
{
    [Theory]
    [InlineData("My_Game-v1.02 (x64)", "My Game")]
    [InlineData("SuperGameDeluxe", "Super Game Deluxe")]
    [InlineData("[Studio] サクラノ詩 Ver.1.01", "サクラノ詩")]
    [InlineData("ＦＵＬＬＷＩＤＴＨ", "FULLWIDTH")]
    [InlineData("game.final", "game final")]
    [InlineData("HTTPServer", "HTTP Server")]
    public void Clean_produces_readable_titles(string input, string expected)
    {
        Assert.Equal(expected, GameTitleGuesser.Clean(input));
    }

    [Fact]
    public void Install_directory_skips_generic_build_folders()
    {
        var path = Path.Combine(Path.GetTempPath(), "Cool Game", "Binaries", "Win64", "Cool.exe");

        Assert.Equal(Path.Combine(Path.GetTempPath(), "Cool Game"), GameTitleGuesser.GuessInstallDirectory(path));
    }
}

public class MainExecutableFinderTests
{
    [Fact]
    public void Excludes_installers_and_redistributables()
    {
        using var dir = new FakeGameDirectory();
        dir.File("MyGame.exe", FakeGameDirectory.Pe(padding: 4096));
        dir.File("unins000.exe", FakeGameDirectory.Pe());
        dir.File("redist/vc_redist.x64.exe", FakeGameDirectory.Pe());
        dir.File("UnityCrashHandler64.exe", FakeGameDirectory.Pe());

        var candidates = MainExecutableFinder.Find(dir.Root, isWindowsHost: true);

        Assert.EndsWith("MyGame.exe", candidates[0].Path, StringComparison.Ordinal);
        Assert.All(candidates.Skip(1), c => Assert.Equal(CandidateRole.Excluded, c.Role));
    }

    [Theory]
    [InlineData("BGI_patch.exe 启动游戏 汉化移植v1.01版本.txt")]
    [InlineData("请运行 BGI_patch.exe.txt")]
    [InlineData("【BGI_patch.exe】で起動してください")]
    public void A_note_naming_the_executable_to_start_decides(string note)
    {
        // Subahibi HD with a translation: three executables of the same size, the note picks one.
        using var dir = new FakeGameDirectory("【PC】素晴日HD版");
        dir.File("BGI.exe", FakeGameDirectory.Pe(padding: 100_000));
        dir.File("BGI-CHS.exe", FakeGameDirectory.Pe(padding: 600_000));
        dir.File("BGI_patch.exe", FakeGameDirectory.Pe(padding: 600_000));
        dir.File(note, []);

        var main = MainExecutableFinder.FindMain(dir.Root, true)!;

        Assert.EndsWith("BGI_patch.exe", main.Path, StringComparison.Ordinal);
        Assert.Equal("named-to-start", main.Reason);
    }

    [Theory]
    [InlineData("BGI.exe", "BGI_CHS.exe")]
    [InlineData("Sakura.exe", "SakuraChs.exe")]
    [InlineData("Game.exe", "Game_cn.exe")]
    [InlineData("Game.exe", "Game汉化版.exe")]
    public void A_translated_program_beside_the_original_is_the_one_to_play(string original, string translated)
    {
        using var dir = new FakeGameDirectory("秽翼的尤斯蒂娅");
        dir.File(original, FakeGameDirectory.Pe(padding: 900_000));
        dir.File(translated, FakeGameDirectory.Pe(padding: 4_000));
        dir.File("ISESUforEustia.exe", FakeGameDirectory.Pe(padding: 900_000));
        dir.File("补丁/" + translated, FakeGameDirectory.Pe(padding: 900_000));

        var result = GameDetector.Detect(dir.Root, isWindowsHost: false);

        Assert.Equal(Path.Combine(dir.Root, translated), result.MainExecutable);
        Assert.False(result.NeedsConfirmation);
    }

    [Fact]
    public void A_suffix_without_an_original_means_nothing()
    {
        using var dir = new FakeGameDirectory("Other");
        dir.File("Tool_cn.exe", FakeGameDirectory.Pe());
        dir.File("Other.exe", FakeGameDirectory.Pe());

        Assert.EndsWith("Other.exe", MainExecutableFinder.FindMain(dir.Root, true)!.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void A_note_without_a_word_for_starting_does_not_count()
    {
        using var dir = new FakeGameDirectory("Game");
        dir.File("Game.exe", FakeGameDirectory.Pe(padding: 100_000));
        dir.File("Tool.exe", FakeGameDirectory.Pe());
        dir.File("Tool.exe 说明.txt", []);

        Assert.EndsWith("Game.exe", MainExecutableFinder.FindMain(dir.Root, true)!.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Unity_layout_picks_exe_next_to_data_folder()
    {
        using var dir = new FakeGameDirectory("Some Title");
        dir.File("Launcher.exe", FakeGameDirectory.Pe(padding: 100_000));
        dir.File("Hollow.exe", FakeGameDirectory.Pe());
        dir.Dir("Hollow_Data");

        Assert.EndsWith("Hollow.exe", MainExecutableFinder.FindMain(dir.Root, true)!.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Rpg_maker_layout_picks_game_exe()
    {
        using var dir = new FakeGameDirectory("RPG");
        dir.File("Game.exe", FakeGameDirectory.Pe());
        dir.File("nw.exe", FakeGameDirectory.Pe(padding: 200_000));
        dir.Dir("www");

        Assert.EndsWith("Game.exe", MainExecutableFinder.FindMain(dir.Root, true)!.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Configuration_tools_get_their_own_role()
    {
        using var dir = new FakeGameDirectory("VN");
        dir.File("vn.exe", FakeGameDirectory.Pe());
        dir.File("data.xp3", [1, 2, 3]);
        dir.File("環境設定.exe", FakeGameDirectory.Pe());

        var candidates = MainExecutableFinder.Find(dir.Root, true);

        Assert.EndsWith("vn.exe", candidates[0].Path, StringComparison.Ordinal);
        Assert.Contains(candidates, c => c.Role == CandidateRole.Configuration && c.Path.EndsWith("環境設定.exe", StringComparison.Ordinal));
    }

    [Fact]
    public void Native_build_is_preferred_on_linux()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        using var dir = new FakeGameDirectory("Indie");
        dir.File("Indie.exe", FakeGameDirectory.Pe());
        dir.File("Indie.x86_64", FakeGameDirectory.Elf());

        Assert.EndsWith("Indie.x86_64", MainExecutableFinder.FindMain(dir.Root, false)!.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Console_programs_rank_below_gui_programs()
    {
        using var dir = new FakeGameDirectory("Thing");
        dir.File("tool.exe", FakeGameDirectory.Pe(subsystem: 3));
        dir.File("app.exe", FakeGameDirectory.Pe(subsystem: 2));

        Assert.EndsWith("app.exe", MainExecutableFinder.FindMain(dir.Root, true)!.Path, StringComparison.Ordinal);
    }
}

public class GameDetectorTests
{
    [Fact]
    public void Windows_exe_is_translated_on_linux_and_native_on_windows()
    {
        using var dir = new FakeGameDirectory("Cool Game");
        var exe = dir.File("bin/Cool.exe", FakeGameDirectory.Pe());

        var linux = GameDetector.Detect(exe, isWindowsHost: false);
        var windows = GameDetector.Detect(exe, isWindowsHost: true);

        Assert.Equal(GameKind.Translated, linux.Kind);
        Assert.Equal(GameKind.Native, windows.Kind);
        Assert.Equal(dir.Root, linux.InstallDirectory);
        Assert.Equal("Cool Game", linux.SuggestedTitle);
    }

    [Fact]
    public void Directory_with_close_candidates_needs_confirmation()
    {
        using var dir = new FakeGameDirectory("Pack");
        dir.File("alpha.exe", FakeGameDirectory.Pe());
        dir.File("beta.exe", FakeGameDirectory.Pe());

        var result = GameDetector.Detect(dir.Root, isWindowsHost: true);

        Assert.True(result.IsSuccess);
        Assert.True(result.NeedsConfirmation);
    }

    [Fact]
    public void Reports_problems()
    {
        using var dir = new FakeGameDirectory("Empty");
        var text = dir.File("readme.txt", "hi"u8.ToArray());
        var msi = dir.File("setup.msi", [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0]);
        var elf = dir.File("game", FakeGameDirectory.Elf());

        Assert.Equal(DetectionProblem.NotExecutable, GameDetector.Detect(text, false).Problem);
        Assert.Equal(DetectionProblem.IsInstaller, GameDetector.Detect(msi, false).Problem);
        Assert.Equal(DetectionProblem.WrongPlatform, GameDetector.Detect(elf, true).Problem);
        Assert.Equal(DetectionProblem.NotFound, GameDetector.Detect(Path.Combine(dir.Root, "nope"), false).Problem);
        Assert.Equal(DetectionProblem.NoExecutableInDirectory, GameDetector.Detect(dir.Root, true).Problem);
    }

    [Fact]
    public void Flags_setup_executables()
    {
        using var dir = new FakeGameDirectory("Setup Game");
        var setup = dir.File("setup.exe", FakeGameDirectory.Pe());

        Assert.True(GameDetector.Detect(setup, true).LooksLikeInstaller);
    }
}
