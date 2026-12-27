using Vintner.Core.Diagnostics;

namespace Vintner.Core.Tests.Diagnostics;

public sealed class DisplaySizeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vintner-displays-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_scaled_desktop_gives_the_size_of_the_display()
    {
        Add("card0-DP-2", true, "2560x1440", "1920x1080");
        Add("card1-eDP-1", false, "2560x1600");
        Assert.Equal((2560, 1440), DisplaySize.Native((2048, 1152), _root));
        Assert.Equal((1440, 2560), DisplaySize.Native((1152, 2048), _root));
        Assert.Equal((2560, 1440), DisplaySize.Native(null, _root));
    }

    [Fact]
    public void What_the_desktop_reports_is_kept_when_the_display_cannot_be_told()
    {
        Assert.Null(DisplaySize.Native(null, _root));
        Assert.Equal((1920, 1080), DisplaySize.Native((1920, 1080), Path.Combine(_root, "missing")));

        Add("card0-DP-1", true, "2560x1440");
        Add("card0-DP-2", true, "3840x2160");
        Assert.Equal((2048, 1152), DisplaySize.Native((2048, 1152), _root));
        Assert.Null(DisplaySize.Native(null, _root));

        // Only the larger one can be shown at 2560 wide or more.
        Assert.Equal((3840, 2160), DisplaySize.Native((3072, 1728), _root));
    }

    private void Add(string name, bool enabled, params string[] modes)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        File.WriteAllText(Path.Combine(directory, "enabled"), enabled ? "enabled\n" : "disabled\n");
        File.WriteAllLines(Path.Combine(directory, "modes"), modes);
    }
}
