using Vintner.Platform.Linux;
using Vintner.Platform.Windows;

namespace Vintner.Platform.Tests;

public class XdgAppPathsTests
{
    private const string Home = "/home/user";

    [Fact]
    public void Defaults_follow_xdg_spec()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "XDG base directories are Linux-only.");

        var paths = XdgAppPaths.Resolve(_ => null, Home);

        Assert.Equal("/home/user/.config/vintner", paths.ConfigDirectory);
        Assert.Equal("/home/user/.local/share/vintner", paths.DataDirectory);
        Assert.Equal("/home/user/.cache/vintner", paths.CacheDirectory);
        Assert.Equal("/home/user/.local/state/vintner", paths.StateDirectory);
    }

    [Fact]
    public void Absolute_environment_overrides_are_used()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "XDG base directories are Linux-only.");

        var env = new Dictionary<string, string?>
        {
            ["XDG_CONFIG_HOME"] = "/cfg",
            ["XDG_DATA_HOME"] = "/data",
            ["XDG_CACHE_HOME"] = "/cache",
            ["XDG_STATE_HOME"] = "/state",
        };

        var paths = XdgAppPaths.Resolve(env.GetValueOrDefault, Home);

        Assert.Equal("/cfg/vintner", paths.ConfigDirectory);
        Assert.Equal("/data/vintner", paths.DataDirectory);
        Assert.Equal("/cache/vintner", paths.CacheDirectory);
        Assert.Equal("/state/vintner", paths.StateDirectory);
    }

    [Theory]
    [InlineData("relative/dir")]
    [InlineData("")]
    [InlineData("   ")]
    public void Relative_or_empty_values_are_ignored(string value)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "XDG base directories are Linux-only.");

        var paths = XdgAppPaths.Resolve(_ => value, Home);

        Assert.Equal("/home/user/.config/vintner", paths.ConfigDirectory);
    }
}

public class WindowsAppPathsTests
{
    private const string LocalAppData = @"C:\Users\u\AppData\Local";
    private const string ExeDir = @"D:\Apps\Vintner";

    [Fact]
    public void Uses_local_app_data_by_default()
    {
        var paths = WindowsAppPaths.Resolve(LocalAppData, ExeDir, _ => false);

        Assert.Equal(Path.Combine(LocalAppData, "Vintner", "data"), paths.DataDirectory);
        Assert.Equal(Path.Combine(LocalAppData, "Vintner", "config"), paths.ConfigDirectory);
    }

    [Fact]
    public void Portable_marker_moves_everything_next_to_executable()
    {
        var marker = Path.Combine(ExeDir, WindowsAppPaths.PortableMarkerFileName);

        var paths = WindowsAppPaths.Resolve(LocalAppData, ExeDir, p => p == marker);

        Assert.Equal(Path.Combine(ExeDir, "UserData", "data"), paths.DataDirectory);
        Assert.Equal(Path.Combine(ExeDir, "UserData", "state"), paths.StateDirectory);
    }
}
