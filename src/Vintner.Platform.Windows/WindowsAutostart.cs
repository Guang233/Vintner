using System.Runtime.Versioning;
using Microsoft.Win32;
using Vintner.Core.Platform;
using Vintner.Platform.Windows.Processes;

namespace Vintner.Platform.Windows;

/// <summary>An entry in the user's <c>Run</c> registry key, the list Task Manager shows as startup apps.</summary>
/// <param name="launcher">How the entry starts Vintner.</param>
/// <param name="keyPath">The key under <c>HKEY_CURRENT_USER</c> that holds the list (tests use their own).</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsAutostart(
    LauncherCommand launcher,
    string keyPath = @"Software\Microsoft\Windows\CurrentVersion") : IAutostart
{
    private const string ValueName = "Vintner";

    private readonly string _command = WindowsCommandLine.Build(launcher.CommandLine(AppCommand.MinimizedOption));
    private readonly string _runKey = keyPath + @"\Run";

    // Task Manager turns an entry off here and leaves the Run value alone.
    private readonly string _switchKey = keyPath + @"\Explorer\StartupApproved\Run";

    public bool IsEnabled
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(_runKey);
            using var switches = Registry.CurrentUser.OpenSubKey(_switchKey);
            var turnedOff = switches?.GetValue(ValueName) is byte[] { Length: > 0 } state && state[0] % 2 == 1;
            return !turnedOff && _command.Equals(run?.GetValue(ValueName) as string, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(_runKey);
        if (enabled)
        {
            run.SetValue(ValueName, _command);
        }
        else
        {
            run.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        using var switches = Registry.CurrentUser.OpenSubKey(_switchKey, writable: true);
        switches?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
