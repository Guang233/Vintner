using System.Runtime.Versioning;
using Microsoft.Win32;
using Vintner.Core.Platform;
using Vintner.Platform.Windows;

namespace Vintner.Platform.Tests;

/// <summary>Uses a key of its own under HKCU\Software, never the user's list of startup programs.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAutostartTests : IDisposable
{
    private static readonly LauncherCommand Launcher = new(@"C:\My Apps\Vintner.exe", []);

    private readonly string _keyPath = @"Software\Vintner.Tests." + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            Registry.CurrentUser.DeleteSubKeyTree(_keyPath, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Enabling_adds_a_run_entry_that_starts_vintner_minimized()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var autostart = new WindowsAutostart(Launcher, _keyPath);
        Assert.False(autostart.IsEnabled);

        autostart.SetEnabled(true);

        Assert.True(autostart.IsEnabled);
        Assert.Equal("\"C:\\My Apps\\Vintner.exe\" --minimized", Read("Run"));
    }

    [Fact]
    public void Disabling_removes_the_entry()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var autostart = new WindowsAutostart(Launcher, _keyPath);
        autostart.SetEnabled(false); // nothing there yet
        autostart.SetEnabled(true);

        autostart.SetEnabled(false);

        Assert.False(autostart.IsEnabled);
        Assert.Null(Read("Run"));
    }

    [Fact]
    public void An_entry_turned_off_in_task_manager_is_off_and_can_be_turned_on_again()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var autostart = new WindowsAutostart(Launcher, _keyPath);
        autostart.SetEnabled(true);

        // Task Manager keeps the Run entry and records its own switch: 2 is on, 3 is off.
        SetTaskManagerSwitch(2);
        Assert.True(autostart.IsEnabled);
        SetTaskManagerSwitch(3);
        Assert.False(autostart.IsEnabled);

        autostart.SetEnabled(true);

        Assert.True(autostart.IsEnabled);
    }

    [Fact]
    public void Another_copy_of_vintner_does_not_count()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        new WindowsAutostart(new LauncherCommand(@"C:\Old\Vintner.exe", []), _keyPath).SetEnabled(true);
        var autostart = new WindowsAutostart(Launcher, _keyPath);
        Assert.False(autostart.IsEnabled);

        autostart.SetEnabled(true);

        Assert.True(autostart.IsEnabled);
    }

    private object? Read(string key)
    {
        using var opened = Registry.CurrentUser.OpenSubKey($@"{_keyPath}\{key}");
        return opened?.GetValue("Vintner");
    }

    private void SetTaskManagerSwitch(byte state)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{_keyPath}\Explorer\StartupApproved\Run");
        key.SetValue("Vintner", new byte[] { state, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
    }
}
