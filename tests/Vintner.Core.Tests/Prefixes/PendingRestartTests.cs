using Vintner.Core.Prefixes;

namespace Vintner.Core.Tests.Prefixes;

/// <summary>Registry lines as Wine 11.23 writes them.</summary>
public class PendingRestartTests
{
    [Fact]
    public void Files_to_replace_and_programs_to_run_once_need_a_restart()
    {
        string[] lines =
        [
            @"[Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce] 1797909556",
            "#time=1dd91c339acfaa4",
            @"""t""=""cmd /c echo hi>>C:\\once.txt""",
            "",
            @"[System\\ControlSet001\\Control\\Session Manager] 1797909545",
            @"""PendingFileRenameOperations""=str(7):""\\??\\C:\\a.txt\0\\??\\C:\\b.txt\0""",
        ];

        Assert.Equal([@"RunOnce ""t""=""cmd /c echo hi>>C:\\once.txt""", "PendingFileRenameOperations"], PendingRestart.FindInRegistry(lines));
    }

    [Fact]
    public void An_ordinary_registry_needs_none()
    {
        string[] lines =
        [
            @"[Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce] 1797909560",
            "#time=1dd91c33c354830",
            "",
            @"[Software\\Microsoft\\Windows\\CurrentVersion\\Run] 1797909560",
            @"""updater""=""C:\\updater.exe""",
            @"[System\\ControlSet001\\Control\\Session Manager] 1797909545",
            @"""PendingFileRenameOperations""=str(7):""""",
            @"[System\\ControlSet001\\Control\\Session Manager\\Environment] 1797909545",
            @"""Path""=""C:\\windows""",
        ];

        Assert.Empty(PendingRestart.FindInRegistry(lines));
    }
}
