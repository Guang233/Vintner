using Vintner.Core.Games;
using Vintner.Core.Platform;

namespace Vintner.Core.Tests.Launching;

public class DesktopShortcutTests
{
    [Theory]
    [InlineData("/usr/bin/vintner", "/usr/bin/vintner")]
    [InlineData("/opt/My Apps/vintner", "\"/opt/My Apps/vintner\"")]
    [InlineData("100%", "100%%")]
    [InlineData("a\"b$c", "\"a\\\\\"b\\\\$c\"")]
    public void Exec_arguments_are_quoted(string argument, string expected) =>
        Assert.Equal(expected, DesktopShortcuts.QuoteExecArgument(argument));

    [Fact]
    public void Desktop_entry_launches_the_game_through_vintner()
    {
        var game = new Game { Title = "サクラノ詩" };
        var entry = DesktopShortcuts.DesktopEntry(game, new LauncherCommand("/usr/bin/dotnet", ["/opt/vintner/Vintner.dll"]), "/data/icons/x.png");

        Assert.Contains("Name=サクラノ詩\n", entry, StringComparison.Ordinal);
        Assert.Contains($"Exec=/usr/bin/dotnet /opt/vintner/Vintner.dll launch {game.Id}\n", entry, StringComparison.Ordinal);
        Assert.Contains("Icon=/data/icons/x.png\n", entry, StringComparison.Ordinal);
        Assert.Contains("Categories=Game;", entry, StringComparison.Ordinal);
        Assert.StartsWith("[Desktop Entry]\nType=Application\n", entry, StringComparison.Ordinal);
        Assert.Contains("Icon=applications-games", DesktopShortcuts.DesktopEntry(game, new LauncherCommand("vintner", []), null), StringComparison.Ordinal);
    }

    [Fact]
    public void Desktop_folder_follows_user_dirs()
    {
        Assert.Equal("/home/u/桌面", ShortcutDirectories.XdgDesktop("/home/u", "XDG_DOWNLOAD_DIR=\"$HOME/下载\"\nXDG_DESKTOP_DIR=\"$HOME/桌面\"\n"));
        Assert.Equal(Path.Combine("/home/u", "Desktop"), ShortcutDirectories.XdgDesktop("/home/u", "# nothing\n"));
    }

    [Theory]
    [InlineData("/home/u/Vintner.AppImage", "/tmp/.mount_VintneAb", "/tmp/.mount_VintneAb/usr/lib/vintner/Vintner", "/home/u/Vintner.AppImage")]
    [InlineData("/home/u/Terminal.AppImage", "/tmp/.mount_TerminXy", "/usr/lib/vintner/Vintner", null)]
    [InlineData(null, null, "/usr/lib/vintner/Vintner", null)]
    public void Shortcuts_start_the_appimage_not_its_mount(string? file, string? mount, string process, string? expected) =>
        Assert.Equal(expected, LauncherCommand.FindAppImage(name => name switch { "APPIMAGE" => file, "APPDIR" => mount, _ => null }, process));
}
