using Vintner.Core.Detection;

namespace Vintner.Core.Tests.Detection;

public sealed class LibraryScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vintner-scan-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Exe(string relative, int padding = 4096)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, FakeGameDirectory.Pe(padding: padding));
        return path;
    }

    private void Text(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "data");
    }

    [Fact]
    public void Finds_games_in_subfolders_and_inside_grouping_folders()
    {
        var sakura = Exe("サクラノ詩/sakura.exe", 400_000);
        Text("サクラノ詩/data.xp3");
        var hollow = Exe("Hollow Knight/hollow_knight.exe", 300_000);
        var a = Exe("Key/Kanon/kanon.exe", 200_000);
        var b = Exe("Key/AIR/air.exe", 200_000);
        Exe("Setups/setup.exe");
        Text("Documents/readme.txt");
        Exe(".hidden/game.exe");
        Exe("steamapps/common/Game/game.exe");

        var found = LibraryScanner.Scan(_root, isWindowsHost: false, new HashSet<string>(), cancellationToken: TestContext.Current.CancellationToken);

        var executables = found.Select(g => g.Detection.MainExecutable).ToList();
        Assert.Equal(4, found.Count);
        Assert.Contains(sakura, executables);
        Assert.Contains(hollow, executables);
        Assert.Contains(a, executables);
        Assert.Contains(b, executables);
    }

    [Fact]
    public void Skips_games_already_in_the_library_and_reports_progress()
    {
        var known = Exe("Known/known.exe", 200_000);
        Exe("New/new.exe", 200_000);
        var folders = new List<string>();

        var found = LibraryScanner.Scan(_root, isWindowsHost: false, new HashSet<string> { known }, new SyncProgress(folders.Add), TestContext.Current.CancellationToken);

        Assert.Equal(["New"], found.Select(g => g.Detection.SuggestedTitle));
        Assert.Contains(Path.Combine(_root, "Known"), folders);
    }

    [Fact]
    public void A_folder_of_a_single_game_is_that_game()
    {
        var game = Exe("game.exe", 200_000);

        var found = LibraryScanner.Scan(_root, isWindowsHost: false, new HashSet<string>(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(game, Assert.Single(found).Detection.MainExecutable);
    }

    [Fact]
    public void Cancellation_stops_the_scan()
    {
        Exe("A/a.exe");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => LibraryScanner.Scan(_root, false, new HashSet<string>(), null, cts.Token));
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
