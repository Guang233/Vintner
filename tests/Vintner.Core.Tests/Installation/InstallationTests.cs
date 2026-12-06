using System.Text;
using Vintner.Core.Detection;
using Vintner.Core.Installation;
using Vintner.Core.Tests.Detection;

namespace Vintner.Core.Tests.Installation;

/// <summary>Builds Windows shortcut files (MS-SHLLINK) for tests.</summary>
internal static class LnkBuilder
{
    public static byte[] Build(string target, string? arguments = null, string? workingDirectory = null, bool unicodeInfo = true)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        uint flags = 0x2 | 0x80; // HasLinkInfo | IsUnicode
        if (workingDirectory is not null)
        {
            flags |= 0x10;
        }

        if (arguments is not null)
        {
            flags |= 0x20;
        }

        w.Write(0x4C);
        w.Write(new byte[16]); // CLSID
        w.Write(flags);
        w.Write(new byte[76 - 24]);

        // LinkInfo with a local base path (ANSI and, optionally, Unicode).
        var ansi = FileNameEncoding.Get(FileNameEncoding.ShiftJis).GetBytes(target + "\0");
        var unicode = Encoding.Unicode.GetBytes(target + "\0");
        var headerSize = unicodeInfo ? 0x24 : 0x1C;
        var volumeOffset = headerSize;
        var volume = new byte[0x10 + 1];
        BitConverter.GetBytes(0x11).CopyTo(volume, 0);
        var basePathOffset = volumeOffset + volume.Length;
        var suffixOffset = basePathOffset + ansi.Length;
        var unicodeOffset = suffixOffset + 1;
        var unicodeSuffixOffset = unicodeOffset + unicode.Length;
        var size = unicodeInfo ? unicodeSuffixOffset + 2 : suffixOffset + 1;
        w.Write(size);
        w.Write(headerSize);
        w.Write(1); // VolumeIDAndLocalBasePath
        w.Write(volumeOffset);
        w.Write(basePathOffset);
        w.Write(0); // network
        w.Write(suffixOffset);
        if (unicodeInfo)
        {
            w.Write(unicodeOffset);
            w.Write(unicodeSuffixOffset);
        }

        w.Write(volume);
        w.Write(ansi);
        w.Write((byte)0);
        if (unicodeInfo)
        {
            w.Write(unicode);
            w.Write((short)0);
        }

        void Text(string value)
        {
            w.Write((ushort)value.Length);
            w.Write(Encoding.Unicode.GetBytes(value));
        }

        if (workingDirectory is not null)
        {
            Text(workingDirectory);
        }

        if (arguments is not null)
        {
            Text(arguments);
        }

        return ms.ToArray();
    }
}

public class FileNameEncodingTests
{
    static FileNameEncodingTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static List<byte[]> Names(int codePage, params string[] names) => names.Select(n => Encoding.GetEncoding(codePage).GetBytes(n)).ToList();

    [Fact]
    public void Detects_shift_jis()
    {
        var ranked = FileNameEncoding.Rank(Names(932, "サクラノ詩/サクラノ詩.exe", "サクラノ詩/環境設定.exe", "サクラノ詩/data/ボイス.xp3", "readme.txt"));

        Assert.Equal(FileNameEncoding.ShiftJis, ranked[0].Name);
        Assert.Contains("サクラノ詩/環境設定.exe", ranked[0].Sample);
    }

    [Fact]
    public void Detects_gbk()
    {
        var ranked = FileNameEncoding.Rank(Names(936, "樱之诗/简体中文补丁.exe", "樱之诗/游戏说明.txt", "樱之诗/存档/系统设置.dat"));

        Assert.Equal(FileNameEncoding.Gbk, ranked[0].Name);
    }

    [Fact]
    public void Detects_big5_and_utf8()
    {
        Assert.Equal(FileNameEncoding.Big5, FileNameEncoding.Rank(Names(950, "遊戲/繁體中文說明.txt", "遊戲/開始遊戲.exe"))[0].Name);
        Assert.Equal(FileNameEncoding.Utf8, FileNameEncoding.Rank(Names(65001, "サクラノ詩/環境設定.exe", "樱之诗/存档.dat"))[0].Name);
        Assert.Equal(FileNameEncoding.Utf8, FileNameEncoding.Rank(Names(65001, "game/start.exe"))[0].Name);
    }
}

public sealed class ShellLinkTests
{
    [Fact]
    public void Reads_unicode_target_arguments_and_working_directory()
    {
        var link = ShellLinkReader.Read(LnkBuilder.Build(@"C:\Program Files\サクラノ詩\sakura.exe", "-window", @"C:\Program Files\サクラノ詩"));

        Assert.Equal(@"C:\Program Files\サクラノ詩\sakura.exe", link.TargetPath);
        Assert.Equal("-window", link.Arguments);
        Assert.Equal(@"C:\Program Files\サクラノ詩", link.WorkingDirectory);
    }

    [Fact]
    public void Reads_ansi_targets_as_shift_jis()
    {
        var link = ShellLinkReader.Read(LnkBuilder.Build(@"C:\ゲーム\起動.exe", unicodeInfo: false));

        Assert.Equal(@"C:\ゲーム\起動.exe", link.TargetPath);
        Assert.Null(link.Arguments);
    }

    [Fact]
    public void Rejects_other_files() => Assert.Throws<InvalidDataException>(() => ShellLinkReader.Read(new byte[100]));
}

public class WineRegistryTests
{
    private const string SystemReg = """
        WINE REGISTRY Version 2
        ;; All keys relative to \\Machine

        #arch=win64

        [Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{A1B2}] 1700000000
        #time=1d9
        "DisplayIcon"="C:\\Program Files\\\x30b5\x30af\x30e9\x30ce\x8a69\\sakura.exe,0"
        "DisplayName"="\x30b5\x30af\x30e9\x30ce\x8a69"
        "InstallLocation"="C:\\Program Files\\\x30b5\x30af\x30e9\x30ce\x8a69"
        "EstimatedSize"=dword:00001000

        [Software\\Wow6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Old Game] 1700000000
        "DisplayName"="Old \"Quoted\" Game"
        "UninstallString"=str(2):"C:\\OldGame\\unins000.exe"

        [Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Old Game\\Nested] 1700000000
        "DisplayName"="Not an entry"
        """;

    [Fact]
    public void Parses_uninstall_entries_with_escapes()
    {
        var entries = WineRegistry.Uninstall(WineRegistry.Parse(SystemReg));

        Assert.Equal(2, entries.Count);
        var sakura = entries.Single(e => e.Key == "{A1B2}");
        Assert.Equal("サクラノ詩", sakura.DisplayName);
        Assert.Equal(@"C:\Program Files\サクラノ詩", sakura.InstallLocation);
        Assert.Equal(@"C:\Program Files\サクラノ詩\sakura.exe,0", sakura.DisplayIcon);
        var old = entries.Single(e => e.Key == "Old Game");
        Assert.Equal("Old \"Quoted\" Game", old.DisplayName);
        Assert.Equal(@"C:\OldGame\unins000.exe", old.UninstallString);
    }
}

public sealed class InstallAnalyzerTests : IDisposable
{
    private readonly FakeGameDirectory _dir = new("prefix");

    public void Dispose() => _dir.Dispose();

    private PrefixInstallEnvironment Prefix()
    {
        _dir.Dir("drive_c/windows/system32");
        _dir.Dir("drive_c/Program Files/Common Files");
        _dir.Dir("drive_c/users/steamuser/Desktop");
        _dir.File("system.reg", Encoding.UTF8.GetBytes("WINE REGISTRY Version 2\n"));
        return new PrefixInstallEnvironment(_dir.Root);
    }

    [Fact]
    public void Shortcuts_and_uninstall_entries_identify_the_game()
    {
        var environment = Prefix();
        var before = environment.Capture();

        // What an installer leaves behind.
        _dir.File("drive_c/Program Files/サクラノ詩/sakura.exe", FakeGameDirectory.Pe(padding: 4096));
        _dir.File("drive_c/Program Files/サクラノ詩/config.exe", FakeGameDirectory.Pe());
        _dir.File("drive_c/Program Files/サクラノ詩/unins000.exe", FakeGameDirectory.Pe());
        var menu = "drive_c/users/steamuser/AppData/Roaming/Microsoft/Windows/Start Menu/Programs/サクラノ詩/";
        _dir.File(menu + "サクラノ詩.lnk", LnkBuilder.Build(@"C:\Program Files\サクラノ詩\SAKURA.EXE", "-full"));
        _dir.File(menu + "環境設定.lnk", LnkBuilder.Build(@"C:\Program Files\サクラノ詩\config.exe"));
        _dir.File(menu + "アンインストール.lnk", LnkBuilder.Build(@"C:\Program Files\サクラノ詩\unins000.exe"));
        _dir.File("system.reg", Encoding.UTF8.GetBytes("""
            WINE REGISTRY Version 2
            [Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Sakura] 1
            "DisplayName"="\x30b5\x30af\x30e9\x30ce\x8a69 Ver1.0"
            "InstallLocation"="C:\\Program Files\\\x30b5\x30af\x30e9\x30ce\x8a69"
            """));

        var candidates = InstallAnalyzer.Analyze(before, environment.Capture(), environment, isWindowsHost: false);

        var best = candidates[0];
        Assert.Equal(Path.Combine(_dir.Root, "drive_c", "Program Files", "サクラノ詩", "sakura.exe"), best.Executable, ignoreCase: OperatingSystem.IsWindows());
        Assert.Equal("サクラノ詩", best.Title);
        Assert.Equal("-full", best.Arguments);
        Assert.Equal(InstallCandidateSource.Shortcut, best.Source);
        Assert.Equal(Path.Combine(_dir.Root, "drive_c", "Program Files", "サクラノ詩"), best.InstallDirectory);
        Assert.DoesNotContain(candidates, c => c.Executable.EndsWith("unins000.exe", StringComparison.Ordinal));
        Assert.Contains(candidates, c => c.Executable.EndsWith("config.exe", StringComparison.Ordinal) && c.Score < best.Score);
    }

    [Fact]
    public void New_folders_are_used_when_there_are_no_shortcuts()
    {
        var environment = Prefix();
        var before = environment.Capture();
        _dir.File("drive_c/Program Files (x86)/Game Studio/Great Game/GreatGame.exe", FakeGameDirectory.Pe(padding: 4096));
        _dir.File("drive_c/MyVN/vn.exe", FakeGameDirectory.Pe(padding: 2048));

        var candidates = InstallAnalyzer.Analyze(before, environment.Capture(), environment, isWindowsHost: false);

        Assert.Contains(candidates, c => c.Executable.EndsWith("GreatGame.exe", StringComparison.Ordinal) && c.Source == InstallCandidateSource.NewDirectory);
        Assert.Contains(candidates, c => c.Executable.EndsWith("vn.exe", StringComparison.Ordinal));
        Assert.DoesNotContain(candidates, c => c.InstallDirectory.Contains("Common Files", StringComparison.Ordinal));
    }

    [Fact]
    public void Maps_other_drives_through_dosdevices()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var environment = Prefix();
        var games = Path.Combine(_dir.Root, "..", "games");
        Directory.CreateDirectory(Path.Combine(games, "Game"));
        File.WriteAllBytes(Path.Combine(games, "Game", "game.exe"), FakeGameDirectory.Pe());
        Directory.CreateDirectory(Path.Combine(_dir.Root, "dosdevices"));
        File.CreateSymbolicLink(Path.Combine(_dir.Root, "dosdevices", "g:"), Path.GetFullPath(games));

        Assert.Equal(Path.Combine(Path.GetFullPath(games), "Game", "game.exe"), environment.ToHostPath(@"G:\game\GAME.exe"));
        Assert.Null(environment.ToHostPath(@"relative\path.exe"));
    }
}
