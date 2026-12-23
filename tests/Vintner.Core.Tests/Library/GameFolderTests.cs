using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;

namespace Vintner.Core.Tests.Library;

public sealed class GameFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vintner-folder-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(params string[] parts)
    {
        var file = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Empty);
        return file;
    }

    private Game Game(string executable) => new()
    {
        InstallDirectory = Path.Combine(_root, "old", "Title"),
        LaunchProfiles = { new LaunchProfile { IsDefault = true, Executable = executable } },
    };

    [Fact]
    public void The_folder_is_found_when_one_above_or_below_is_picked()
    {
        var program = Path.Combine("bin", "Game.exe");
        Put("new", "Renamed", "bin", "Game.exe");
        var expected = Path.Combine(_root, "new", "Renamed");

        Assert.Equal(expected, GameFolder.Find(Game(program), expected + Path.DirectorySeparatorChar));
        Assert.Equal(expected, GameFolder.Find(Game(program), Path.Combine(_root, "new")));
        Assert.Equal(expected, GameFolder.Find(Game(program), Path.Combine(expected, "bin")));
        Assert.Null(GameFolder.Find(Game("Other.exe"), expected));
        Assert.Null(GameFolder.Find(Game(program), Path.Combine(_root, "missing", "a", "b", "c")));
    }

    [Fact]
    public void Among_several_only_the_one_with_the_old_name_is_taken()
    {
        Put("new", "A", "Game.exe");
        Put("new", "B", "Game.exe");
        Assert.Null(GameFolder.Find(Game("Game.exe"), Path.Combine(_root, "new")));

        Put("new", "Title", "Game.exe");
        Assert.Equal(Path.Combine(_root, "new", "Title"), GameFolder.Find(Game("Game.exe"), Path.Combine(_root, "new")));
    }

    [Fact]
    public void Paths_inside_the_folder_follow_and_others_stay()
    {
        var from = Path.Combine(_root, "old", "Title");
        var to = Path.Combine(_root, "new");
        var outside = Path.Combine(_root, "old", "Title 2", "x.exe");
        var game = Game(Path.Combine(from, "Game.exe"));
        game.LaunchProfiles[0].Settings = new LaunchSettings { WorkingDirectory = Path.Combine(from, "data") };
        game.LaunchProfiles.Add(new LaunchProfile { Executable = outside });
        game.LaunchProfiles.Add(new LaunchProfile { Executable = "config.exe" });
        Assert.Equal("Game.exe", GameFolder.MainProgram(game));

        GameFolder.Follow(game, from, to);

        Assert.Equal(to, game.InstallDirectory);
        Assert.Equal([Path.Combine(to, "Game.exe"), outside, "config.exe"], game.LaunchProfiles.Select(p => p.Executable));
        Assert.Equal(Path.Combine(to, "data"), game.LaunchProfiles[0].Settings.WorkingDirectory);
    }
}
