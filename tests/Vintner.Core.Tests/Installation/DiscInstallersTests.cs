using Vintner.Core.Installation;

namespace Vintner.Core.Tests.Installation;

public sealed class DiscInstallersTests
{
    [Theory]
    [InlineData("game.msi,setup.exe,readme.txt", null, "setup.exe,game.msi")]
    [InlineData("menu.exe,disc/setup.exe", "[autorun]\nopen=MENU.EXE", "menu.exe,disc/setup.exe")]
    [InlineData("start.exe", "[AutoRun]\r\nOpen = \".\\start.exe\" /x\r\n", "start.exe")]
    [InlineData("インストール.exe,game.exe", null, "インストール.exe,game.exe")]
    [InlineData("game.exe,data/a.xp3", null, "")]
    [InlineData("game.exe,tools/directx/setup.exe", null, "")]
    [InlineData("game.exe", "[autorun]\nicon=game.ico\nopen=missing.exe", "")]
    public void The_installer_is_found(string files, string? autorun, string expected) =>
        Assert.Equal(expected, string.Join(",", DiscInstallers.Find(files.Split(','), autorun)));
}
