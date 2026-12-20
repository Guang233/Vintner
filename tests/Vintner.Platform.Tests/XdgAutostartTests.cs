using Vintner.Core.Platform;
using Vintner.Platform.Linux;

namespace Vintner.Platform.Tests;

public sealed class XdgAutostartTests : IDisposable
{
    private static readonly LauncherCommand Launcher = new("/opt/My Apps/vintner", []);

    private readonly string _configHome = Path.Combine(Path.GetTempPath(), "vintner-autostart-" + Guid.NewGuid().ToString("N"));

    private string Entry => Path.Combine(_configHome, "autostart", "vintner.desktop");

    public void Dispose()
    {
        if (Directory.Exists(_configHome))
        {
            Directory.Delete(_configHome, recursive: true);
        }
    }

    [Fact]
    public void Enabling_adds_an_entry_that_starts_vintner_minimized()
    {
        var autostart = new XdgAutostart(_configHome, Launcher);
        Assert.False(autostart.IsEnabled);

        autostart.SetEnabled(true);

        Assert.True(autostart.IsEnabled);
        var lines = File.ReadAllLines(Entry);
        Assert.Equal("[Desktop Entry]", lines[0]);
        Assert.Contains("Type=Application", lines);
        Assert.Contains("Name=Vintner", lines);
        Assert.Contains("Exec=\"/opt/My Apps/vintner\" --minimized", lines);
    }

    [Fact]
    public void Disabling_removes_the_entry()
    {
        var autostart = new XdgAutostart(_configHome, Launcher);
        autostart.SetEnabled(false); // nothing there yet
        autostart.SetEnabled(true);

        autostart.SetEnabled(false);

        Assert.False(autostart.IsEnabled);
        Assert.False(File.Exists(Entry));
    }

    [Theory]
    [InlineData("Hidden=true")]
    [InlineData("X-GNOME-Autostart-enabled=false")]
    public void An_entry_the_desktop_turned_off_is_off_and_can_be_turned_on_again(string marker)
    {
        var autostart = new XdgAutostart(_configHome, Launcher);
        autostart.SetEnabled(true);
        File.AppendAllText(Entry, marker + "\n");
        Assert.False(autostart.IsEnabled);

        autostart.SetEnabled(true);

        Assert.True(autostart.IsEnabled);
    }

    [Fact]
    public void Another_copy_of_vintner_does_not_count()
    {
        new XdgAutostart(_configHome, new LauncherCommand("/old/vintner", [])).SetEnabled(true);
        var autostart = new XdgAutostart(_configHome, Launcher);
        Assert.False(autostart.IsEnabled);

        autostart.SetEnabled(true);

        Assert.True(autostart.IsEnabled);
    }
}
