using Vintner.Core.Platform;

namespace Vintner.Platform.Linux;

/// <summary>A desktop entry in the user's autostart folder (Desktop Application Autostart Specification).</summary>
/// <param name="configHome">The user's <c>$XDG_CONFIG_HOME</c>.</param>
/// <param name="launcher">How the entry starts Vintner.</param>
public sealed class XdgAutostart(string configHome, LauncherCommand launcher) : IAutostart
{
    private readonly string _entry = Path.Combine(configHome, "autostart", "vintner.desktop");

    private readonly string _exec = "Exec=" + string.Join(' ',
        launcher.CommandLine(AppCommand.MinimizedOption).Select(DesktopShortcuts.QuoteExecArgument));

    public bool IsEnabled
    {
        get
        {
            if (!File.Exists(_entry))
            {
                return false;
            }

            // Desktops turn an entry off by adding one of these keys instead of deleting it.
            var lines = File.ReadAllLines(_entry);
            return lines.Contains(_exec) && !lines.Contains("Hidden=true") && !lines.Contains("X-GNOME-Autostart-enabled=false");
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_entry)!);
            File.WriteAllText(_entry, $"[Desktop Entry]\nType=Application\nName=Vintner\n{_exec}\nTerminal=false\n");
        }
        else if (File.Exists(_entry))
        {
            File.Delete(_entry);
        }
    }
}
