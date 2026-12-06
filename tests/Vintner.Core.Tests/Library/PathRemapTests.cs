using Vintner.Core.Library;

namespace Vintner.Core.Tests.Library;

public class PathRemapTests
{
    [Theory]
    [InlineData("/home/old/Games/Celeste", "/home/old/Games", "/mnt/games", "/mnt/games/Celeste")]
    [InlineData("/home/old/Games", "/home/old/Games/", "/mnt/games", "/mnt/games")]
    [InlineData("/home/old/GamesX/Celeste", "/home/old/Games", "/mnt/games", "/home/old/GamesX/Celeste")]
    [InlineData(@"D:\Games\サクラノ詩\sakura.exe", @"d:\games", "/mnt/d/Games", "/mnt/d/Games/サクラノ詩/sakura.exe")]
    [InlineData("/home/u/Games/A", "/home/u/Games", @"E:\Games", @"E:\Games\A")]
    public void Replaces_prefixes(string path, string from, string to, string expected) =>
        Assert.Equal(expected, PathRemap.Apply(path, [new PathMapping(from, to)]));

    [Fact]
    public void The_longest_mapping_wins_and_unmatched_paths_stay()
    {
        PathMapping[] mappings = [new("/data", "/x"), new("/data/games", "/y")];
        Assert.Equal("/y/A", PathRemap.Apply("/data/games/A", mappings));
        Assert.Equal("/x/other", PathRemap.Apply("/data/other", mappings));
        Assert.Equal("/elsewhere", PathRemap.Apply("/elsewhere", mappings));
    }

    [Fact]
    public void Suggests_the_most_common_parent_folders()
    {
        var suggestions = PathRemap.Suggest(["/old/Games/A", "/old/Games/B", "/old/VN/C", @"D:\Games\D"]);
        Assert.Equal(["/old/Games", "/old/VN", @"D:\Games"], suggestions);
    }
}
