using Vintner.Core.Saves;

namespace Vintner.Core.Tests.Saves;

public sealed class SaveScannerTests : IDisposable
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UtcNow.AddMinutes(-10);

    private readonly string _root = Directory.CreateTempSubdirectory("vintner-saves-").FullName;

    private string Game => Path.Combine(_root, "game");

    private string User => Path.Combine(_root, "users", "steamuser");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Put(string directory, string file, bool changed = true, int bytes = 1)
    {
        var path = Path.Combine(directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTimeUtc(path, changed ? DateTime.UtcNow : Start.UtcDateTime.AddDays(-1));
    }

    private IReadOnlyList<SaveCandidate> Scan(bool inPrefix = true) => SaveScanner.Scan(new SaveRoots(Game, User, inPrefix), Start, TestContext.Current.CancellationToken);

    [Fact]
    public void Changed_files_lead_to_folders_and_numbered_names()
    {
        Put(Game, "data.xp3", changed: false);
        Put(Game, "savedata/data01.ksd");
        Put(Game, "savedata/old.ksd", changed: false);
        Put(Game, "save12.dat");
        Put(Game, "error.log");
        Put(User, "AppData/Roaming/Brand/Title/global.sav");
        Put(User, "AppData/Local/Temp/x.bin");
        Put(User, "AppData/Local/ShaderCache/y.bin");

        Assert.Equal(
            [
                new SaveLocation(SaveRoot.Game, "", "save*.dat"),
                new SaveLocation(SaveRoot.Game, "savedata"),
                new SaveLocation(SaveRoot.User, "AppData/Roaming/Brand/Title"),
            ],
            Scan().Select(c => c.Location));
        Assert.All(Scan(), c => Assert.True(c.Recommended));
    }

    [Fact]
    public void A_numbered_name_does_not_take_in_other_files()
    {
        Put(Game, "1.dat");
        Put(Game, "2.dat", changed: false);
        Put(Game, "data.dat", changed: false);
        Put(Game, "0001");
        Put(Game, "game.exe", changed: false);
        var roots = new SaveRoots(Game, User, true);

        Assert.Equal(
            ["0001", "1.dat", "2.dat"],
            Scan().SelectMany(c => roots.Files(c.Location)).Select(f => f.Relative).Order(StringComparer.Ordinal));
        Assert.False(roots.Covers(new SaveLocation(SaveRoot.Game, "", "*.dat"), Path.Combine(Game, "data.dat")));
    }

    [Fact]
    public void A_folder_per_slot_becomes_their_parent()
    {
        Put(Game, "save/1/a.dat");
        Put(Game, "save/2/a.dat");
        Put(Game, "save/3/a.dat");
        Put(User, "AppData/Roaming/A/x.dat");
        Put(User, "AppData/Roaming/B/x.dat");
        Put(User, "AppData/Roaming/C/x.dat");

        Assert.Equal(
            ["save", "AppData/Roaming/A", "AppData/Roaming/B", "AppData/Roaming/C"], // never all of AppData
            Scan().Select(c => c.Location.Path));
    }

    [Fact]
    public void Settings_alone_are_offered_but_not_recommended()
    {
        Put(Game, "config/game.ini");

        Assert.False(Assert.Single(Scan()).Recommended);
    }

    [Fact]
    public void The_real_home_directory_is_not_searched()
    {
        Put(Game, "savedata/a.dat");
        Put(User, "Documents/letter.odt");

        Assert.Equal("savedata", Assert.Single(Scan(inPrefix: false)).Location.Path);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("a/../../outside")]
    [InlineData("/etc")]
    public void Paths_that_leave_their_root_are_not_resolved(string path) =>
        Assert.Null(new SaveRoots(Game, User, true).Resolve(new SaveLocation(SaveRoot.Game, path)));
}
