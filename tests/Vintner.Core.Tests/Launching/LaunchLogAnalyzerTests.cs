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
        Assert.Empty(LaunchLogAnalyzer.Analyze("nothing useful", 0, TimeSpan.FromSeconds(4)));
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
