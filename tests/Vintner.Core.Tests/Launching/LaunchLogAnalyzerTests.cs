using System.Text;
using Vintner.Core.Games;
using Vintner.Core.Launching;

namespace Vintner.Core.Tests.Launching;

/// <summary>Samples are real output shapes of Wine 10/11, winedbg, Proton 10 and Ren'Py 8.</summary>
public class LaunchLogAnalyzerTests
{
    private const string MissingDll = """
        0024:err:module:import_dll Library d3dx9_43.dll (which is needed by L"Z:\\games\\vn\\game.exe") not found
        0024:err:module:import_dll Library d3dx9_43.dll (which is needed by L"Z:\\games\\vn\\game.exe") not found
        0024:err:module:import_dll Library oddity.dll (which is needed by L"Z:\\games\\vn\\plugin.dll") not found
        0024:err:module:loader_init Importing dlls for L"Z:\\games\\vn\\game.exe" failed, status c0000135
        """;

    private const string WinedbgCrash = """
        wine: Unhandled exception 0x0eedfade in thread 24 at address 7B012345 (thread 0024), starting debugger...
        Unhandled exception: 0x0eedfade in 32-bit code (0x7b012345).
        Register dump:
         CS:0023 SS:002b DS:002b ES:002b FS:0063 GS:006b
        Backtrace:
        =>0 0x7b012345 RaiseException+0x55() in kernelbase (0x0061fdd8)
          1 0x00403f2a in game (+0x3f2a) (0x0061fe30)
          2 0x00401234 in game (+0x1234) (0x0061fe80)
        Modules:
        Module	Address			Debug info	Name (27 modules)
        PE	  400000-  4a3000	Deferred        game
        """;

    private const string ProtonTraceback = """
        ProtonFixes[205578] INFO: Using early stage global defaults for UNKNOWN (0)
        Traceback (most recent call last):
          File "/home/u/.steam/root/compatibilitytools.d/GE-Proton10-34/proton", line 2386, in <module>
            g_session.init_session(sys.argv[1] != "runinprefix")
          File "/home/u/.local/share/Steam/compatibilitytools.d/GE-Proton10-34/filelock.py", line 384, in _acquire
            fd = os.open(self._lock_file, open_mode)
        PermissionError: [Errno 13] Permission denied: '/mnt/games/pfx.lock'
        """;

    [Fact]
    public void Missing_dlls_name_the_winetricks_verb_once()
    {
        var findings = LaunchLogAnalyzer.Analyze(MissingDll);

        Assert.Equal(2, findings.Count);
        Assert.Equal(LaunchFindingKind.MissingDll, findings[0].Kind);
        Assert.Equal("Launch.Finding.MissingDll.Verb", findings[0].Message.Key);
        Assert.Equal("d3dx9", findings[0].Message.Arguments!["verb"]);
        Assert.Equal(@"Z:\games\vn\game.exe", findings[0].Message.Arguments!["by"]);
        Assert.Equal("Launch.Finding.MissingDll", findings[1].Message.Key);
        Assert.False(findings[0].IsCrash);
    }

    [Fact]
    public void Wine_crash_keeps_the_backtrace_but_not_the_module_list()
    {
        var finding = Assert.Single(LaunchLogAnalyzer.Analyze(WinedbgCrash));

        Assert.Equal(LaunchFindingKind.WineCrash, finding.Kind);
        Assert.Equal("Launch.Finding.WineCrash.Backtrace", finding.Message.Key);
        Assert.Equal("exception 0x0eedfade (unhandled Delphi exception)", finding.Message.Arguments!["what"]);
        Assert.Contains("1 0x00403f2a in game (+0x3f2a)", finding.Evidence, StringComparison.Ordinal);
        Assert.DoesNotContain("Modules:", finding.Evidence, StringComparison.Ordinal);
        Assert.True(finding.IsCrash);
    }

    [Fact]
    public void Page_faults_and_winedbg_lines_are_understood()
    {
        var finding = Assert.Single(LaunchLogAnalyzer.Analyze(
            "wine: Unhandled page fault on write access to 00000010 at address 0045A1B2 (thread 0130), starting debugger..."));
        Assert.Equal("page fault on write access to 00000010 at address 0045A1B2", finding.Message.Arguments!["what"]);

        finding = Assert.Single(LaunchLogAnalyzer.Analyze("Unhandled exception: unimplemented function msvcp140.dll._Thrd_sleep called in 64-bit code (0x000000017000a8c4)."));
        Assert.Equal("unimplemented function msvcp140.dll._Thrd_sleep called", finding.Message.Arguments!["what"]);
    }

    [Fact]
    public void Python_tracebacks_end_at_the_error_line()
    {
        var finding = Assert.Single(LaunchLogAnalyzer.Analyze(ProtonTraceback));

        Assert.Equal(LaunchFindingKind.PythonError, finding.Kind);
        Assert.Equal("PermissionError: [Errno 13] Permission denied: '/mnt/games/pfx.lock'", finding.Message.Arguments!["error"]);
        Assert.StartsWith("Traceback (most recent call last):", finding.Evidence, StringComparison.Ordinal);
        Assert.EndsWith("Permission denied: '/mnt/games/pfx.lock'", finding.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_that_Vintner_writes_in_between_are_not_part_of_an_error()
    {
        var finding = Assert.Single(LaunchLogAnalyzer.Analyze("""
            Traceback (most recent call last):
              File "game/script.py", line 3, in <module>
            [vintner] game process detected: game.exe (1234)
            ValueError: broken save data
            """));

        Assert.Equal("ValueError: broken save data", finding.Message.Arguments!["error"]);
        Assert.DoesNotContain("[vintner]", finding.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Dotnet_exceptions_keep_their_stack()
    {
        var finding = Assert.Single(LaunchLogAnalyzer.Analyze("""
            Unhandled exception. System.IO.FileNotFoundException: Could not find file 'Z:\data.pak'.
               at System.IO.FileStream..ctor(String path)
               at Game.Program.Main()
            something else
            """));

        Assert.Equal(LaunchFindingKind.DotNetException, finding.Kind);
        Assert.Equal("System.IO.FileNotFoundException: Could not find file 'Z:\\data.pak'.", finding.Message.Arguments!["error"]);
        Assert.EndsWith("at Game.Program.Main()", finding.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Vulkan_and_video_problems_are_hints()
    {
        var findings = LaunchLogAnalyzer.Analyze("""
            0028:err:vulkan:wine_vk_init Failed to load Wine graphics driver supporting Vulkan.
            0110:err:quartz:filter_graph_render Failed to render pin.
            0110:err:quartz:filter_graph_render Failed to render pin.
            """);

        Assert.Equal([LaunchFindingKind.VulkanUnavailable, LaunchFindingKind.VideoPlayback], findings.Select(f => f.Kind));
        Assert.Equal("quartz", findings[1].Message.Arguments!["module"]);
        Assert.All(findings, f => Assert.False(f.IsCrash));
    }

    [Fact]
    public void Signals_and_early_exits_explain_the_exit_code()
    {
        Assert.Equal("SIGABRT, aborted", Assert.Single(LaunchLogAnalyzer.Analyze(string.Empty, 134)).Message.Arguments!["name"]);
        Assert.Equal(LaunchFindingKind.EarlyExit, Assert.Single(LaunchLogAnalyzer.Analyze("nothing useful", 3, TimeSpan.FromSeconds(4))).Kind);
        Assert.Empty(LaunchLogAnalyzer.Analyze("nothing useful", 3, TimeSpan.FromMinutes(40)));
        Assert.Empty(LaunchLogAnalyzer.Analyze("nothing useful", 0, TimeSpan.FromMinutes(1)));
        var quick = Assert.Single(LaunchLogAnalyzer.Analyze("nothing useful", 0, TimeSpan.FromSeconds(4)));
        Assert.Equal(LaunchFindingKind.QuickExit, quick.Kind);
        Assert.False(quick.IsProblem);
    }

    [Theory]
    [InlineData("exit code=241, ran for 00:00:06", LaunchFindingKind.EarlyExit)]
    [InlineData("exit code=0, ran for 00:00:14", LaunchFindingKind.QuickExit)]
    [InlineData("exit code=139 (killed by SIGSEGV, segmentation fault), ran for 01:20:14", LaunchFindingKind.Signal)]
    [InlineData("exit code=0, ran for 01:20:14", null)]
    [InlineData("exit code=unknown, ran for 00:00:03", null)]
    public void The_exit_is_read_from_the_log_when_it_is_opened_later(string ended, LaunchFindingKind? expected)
    {
        var line = $"=== Ended: reason=Exited, {ended}, played=00:00:01 ===";

        Assert.Equal(expected, LaunchLogAnalyzer.Analyze(line).Select(f => (LaunchFindingKind?)f.Kind).SingleOrDefault());

        // Stopped from Vintner: whatever follows is no failure of the game.
        Assert.Empty(LaunchLogAnalyzer.Analyze($"{LaunchLogAnalyzer.StopRequested}\nwine: Unhandled page fault on read access to 00000000 at address 0040123A\n{line}"));
    }

    [Fact]
    public void A_dll_with_an_unreadable_path_is_a_path_problem_not_a_missing_dll()
    {
        // 樱花萌放: SakuraChs.exe injects filter.dll with its full path in GBK.
        const string log = """
            0218:err:module:import_dll Library S:\my games\\u04e3\ufffd\ufffd\ufffd\u0237\ufffd\filter.dll (which is needed by L"S:\\my games\\\6a31\82b1\840c\653e\\Sakura.exe") not found
            """;
        var finding = Assert.Single(LaunchLogAnalyzer.Analyze(log.Replace(@"\u04e3\ufffd\ufffd\ufffd\u0237\ufffd", "\u04e3\ufffd\ufffd\ufffd\u0237\ufffd", StringComparison.Ordinal), 0, TimeSpan.FromSeconds(10)));

        Assert.Equal(LaunchFindingKind.PathCharacters, finding.Kind);
        Assert.True(finding.IsProblem);
        Assert.Equal("filter.dll", finding.Message.Arguments!["dll"]);
        Assert.Contains(@"S:\my games\樱花萌放\Sakura.exe", finding.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Message_boxes_are_decoded_and_explain_an_early_end()
    {
        // As Wine prints it with WINEDEBUG=+msgbox (and with a debug launch's time stamps).
        const string log = """
            013c:trace:msgbox:MSGBOX_OnInit L"Member \"KAGWindow_config\" does not exist"
            013c:trace:msgbox:MSGBOX_OnInit L"Member \"KAGWindow_config\" does not exist"
            101.250:013c:0140:trace:msgbox:MSGBOX_OnInit L"\8bf7\63d2\5165\5149\76d8\nD:\\"...
            013c:trace:msgbox:MSGBOX_OnInit L"\5a4d\0090\0003"
            013c:trace:msgbox:MSGBOX_OnInit L"\786e\5b9a\8981\9000\51fa\5417\ff1f"
            """;

        var findings = LaunchLogAnalyzer.Analyze(log, 0, TimeSpan.FromSeconds(14));

        Assert.All(findings, f => Assert.Equal(LaunchFindingKind.GameMessage, f.Kind));
        Assert.Equal(
            ["Member \"KAGWindow_config\" does not exist", "请插入光盘\nD:\\", "确定要退出吗？"],
            findings.Select(f => f.Message.Arguments!["text"]));
        Assert.Equal([true, true, false], findings.Select(f => f.ExplainsExit));

        // While playing, a message is nothing to report at the end.
        Assert.All(LaunchLogAnalyzer.Analyze(log, 0, TimeSpan.FromHours(1)), f => Assert.False(f.IsProblem));
    }

    [Fact]
    public void Analysis_stops_at_an_earlier_diagnosis_and_formats_one()
    {
        var log = WinedbgCrash + "\n" + LaunchLogAnalyzer.Format(LaunchLogAnalyzer.Analyze(WinedbgCrash)) + MissingDll;

        Assert.Single(LaunchLogAnalyzer.Analyze(log));
        Assert.Contains("- crash in Wine: exception 0x0eedfade (unhandled Delphi exception)", log, StringComparison.Ordinal);
        Assert.Equal(LaunchLogAnalyzer.DiagnosisHeader + "\nNo known problem found.\n", LaunchLogAnalyzer.Format([]));
    }
}

public sealed class GameLogFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vintner-gamelogs-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, string text, DateTime? modified = null, Encoding? encoding = null)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        if (modified is { } time)
        {
            File.SetLastWriteTimeUtc(path, time);
        }

        return path;
    }

    private LaunchPlan Plan() => new()
    {
        GameId = Guid.NewGuid(),
        ProfileId = Guid.NewGuid(),
        GameTitle = "VN",
        InstallDirectory = Path.Combine(_root, "game"),
        ExecutablePath = Path.Combine(_root, "game", "vn.exe"),
        Command = ["proton", "run", "vn.exe"],
        WorkingDirectory = Path.Combine(_root, "game"),
        EnvironmentSet = new Dictionary<string, string> { ["STEAM_COMPAT_DATA_PATH"] = Path.Combine(_root, "prefix") },
    };

    [Fact]
    public void Finds_logs_written_during_the_session_in_the_game_and_the_prefix()
    {
        var start = DateTime.UtcNow.AddSeconds(-5);
        Write("game/traceback.txt", "Full traceback:\n  File \"script.rpy\"\nNameError: x\n");
        Write("game/old.log", "from last week", DateTime.UtcNow.AddDays(-7));
        Write("game/save/slot1.sav", "binary");
        Write("prefix/pfx/drive_c/users/steamuser/AppData/LocalLow/Studio/Game/Player.log", "NullReferenceException\n  at Game.Start ()\n");
        Write("prefix/pfx/drive_c/users/steamuser/AppData/Local/Temp/huge.log", "temp is skipped");
        var plan = Plan();

        var files = GameLogFiles.Find(GameLogFiles.Roots(plan), start);

        Assert.Equal(["Player.log", "traceback.txt"], files.Select(f => f.Name).Order(StringComparer.Ordinal));
        var section = GameLogFiles.Format(files);
        Assert.StartsWith(LaunchLogAnalyzer.GameFilesHeader, section, StringComparison.Ordinal);
        Assert.Contains("NameError: x", section, StringComparison.Ordinal);
        Assert.Contains("at Game.Start ()", section, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(_root, "prefix", "pfx"), GameLogFiles.WinePrefix(plan));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Utf16_logs_are_decoded(bool byteOrderMark)
    {
        // Kirikiri's savedata/krkr.console.log, long enough that only its end is read.
        var lines = Enumerable.Range(0, 20000).Select(i => $"21:03:26 line {i}").Append("21:03:26 Member \"KAGWindow_config\" does not exist");
        var path = Write("game/savedata/krkr.console.log", string.Join("\r\n", lines) + "\r\n", encoding: new UnicodeEncoding(false, byteOrderMark));

        var section = GameLogFiles.Format([new FileInfo(path)]);

        Assert.Contains("21:03:26 Member \"KAGWindow_config\" does not exist\n", section, StringComparison.Ordinal);
        Assert.Contains("21:03:26 line 19999\n", section, StringComparison.Ordinal);
        Assert.DoesNotContain("\0", section, StringComparison.Ordinal);
    }

    [Fact]
    public void Japanese_logs_are_decoded()
    {
        var shiftJis = Vintner.Core.Installation.FileNameEncoding.Get(Vintner.Core.Installation.FileNameEncoding.ShiftJis);
        var path = Write("game/error.log", "エラー：ファイルが見つかりません\n", encoding: shiftJis);

        var section = GameLogFiles.Format([new FileInfo(path)]);

        Assert.Contains("エラー：ファイルが見つかりません", section, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Player.log", true)]
    [InlineData("traceback.txt", true)]
    [InlineData("crash_2026.txt", true)]
    [InlineData("minidump.dmp", true)]
    [InlineData("readme.txt", false)]
    [InlineData("save01.dat", false)]
    public void Recognises_log_names(string name, bool expected) => Assert.Equal(expected, GameLogFiles.IsCandidate(name));
}
