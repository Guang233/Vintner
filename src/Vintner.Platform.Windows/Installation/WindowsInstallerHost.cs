using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Vintner.Core.Installation;
using Vintner.Core.Prefixes;
using Vintner.Core.Tasks;

namespace Vintner.Platform.Windows.Installation;

/// <summary>Runs installers directly on Windows (docs/modules/04-installation.md §3).</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsInstallerHost : IInstallerHost
{
    public IInstallEnvironment CreateEnvironment(Prefix? prefix) => new WindowsInstallEnvironment();

    public Task PrepareAsync(Prefix? prefix, ITaskContext context) => Task.CompletedTask;

    public async Task<int?> RunAsync(Prefix? prefix, string installer, ITaskContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var msi = Path.GetExtension(installer).Equals(".msi", StringComparison.OrdinalIgnoreCase);

        // The shell handles UAC elevation requested by the installer's manifest.
        var psi = msi
            ? new ProcessStartInfo("msiexec.exe") { UseShellExecute = true, Arguments = $"/i \"{installer}\"" }
            : new ProcessStartInfo(installer) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(installer) };
        context.Log("> " + installer);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("The installer did not start.");
        await process.WaitForExitAsync(context.CancellationToken).ConfigureAwait(false);
        return process.ExitCode;
    }
}

/// <summary>Start menus, desktops, Program Files and the Uninstall registry keys of this machine.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsInstallEnvironment : IInstallEnvironment
{
    private const string UninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallPath32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public InstallSnapshot Capture()
    {
        var shortcuts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu,
                     Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
                 })
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length > 0 && Directory.Exists(path))
            {
                shortcuts.UnionWith(Directory.EnumerateFiles(path, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }));
            }
        }

        var uninstall = new Dictionary<string, UninstallEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, name) in new[] { (Registry.LocalMachine, "HKLM"), (Registry.CurrentUser, "HKCU") })
        {
            foreach (var path in new[] { UninstallPath, UninstallPath32 })
            {
                using var key = hive.OpenSubKey(path);
                foreach (var sub in key?.GetSubKeyNames() ?? [])
                {
                    using var entry = key!.OpenSubKey(sub);
                    if (entry is not null)
                    {
                        uninstall[$"{name}\\{path}\\{sub}"] = new UninstallEntry(
                            sub,
                            entry.GetValue("DisplayName") as string,
                            entry.GetValue("InstallLocation") as string is { Length: > 0 } location ? location : null,
                            entry.GetValue("DisplayIcon") as string is { Length: > 0 } icon ? icon : null,
                            entry.GetValue("UninstallString") as string);
                    }
                }
            }
        }

        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                 })
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length > 0 && Directory.Exists(path))
            {
                directories.UnionWith(Directory.EnumerateDirectories(path));
            }
        }

        var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        if (Directory.Exists(programs))
        {
            directories.UnionWith(Directory.EnumerateDirectories(programs));
        }

        return new InstallSnapshot(shortcuts, uninstall, directories);
    }

    public string? ToHostPath(string windowsPath)
    {
        ArgumentNullException.ThrowIfNull(windowsPath);
        var path = Environment.ExpandEnvironmentVariables(windowsPath.Trim().Trim('"'));
        return Path.IsPathFullyQualified(path) ? path : null;
    }
}
