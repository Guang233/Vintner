using Vintner.Core.Detection;

namespace Vintner.Core.Installation;

/// <summary>Where installed programs leave traces (docs/modules/04-installation.md §3.1).</summary>
/// <param name="Shortcuts">Host paths of <c>.lnk</c> files on desktops and in start menus.</param>
/// <param name="Uninstall">Uninstall registry entries by key.</param>
/// <param name="Directories">Host paths of top-level install directories (<c>Program Files</c> children etc.).</param>
public sealed record InstallSnapshot(
    IReadOnlySet<string> Shortcuts,
    IReadOnlyDictionary<string, UninstallEntry> Uninstall,
    IReadOnlySet<string> Directories);

/// <summary>Captures snapshots and maps Windows paths to host paths (a Wine prefix, or Windows itself).</summary>
public interface IInstallEnvironment
{
    InstallSnapshot Capture();

    /// <summary>Host path for a Windows path such as <c>C:\Program Files\Game\game.exe</c>, or null.</summary>
    string? ToHostPath(string windowsPath);
}

public enum InstallCandidateSource
{
    Shortcut,
    Uninstall,
    NewDirectory,
}

/// <summary>A program the installer added, offered as the game's main executable.</summary>
public sealed record InstallCandidate(
    string Executable,
    string? Arguments,
    string Title,
    string InstallDirectory,
    InstallCandidateSource Source,
    double Score);

/// <summary>Turns before/after snapshots into ranked main executable candidates.</summary>
public static class InstallAnalyzer
{
    private static readonly string[] Unwanted =
    [
        "unins", "uninst", "uninstall", "アンインストール", "削除", "卸载", "卸載", "readme", "manual", "マニュアル", "説明書", "website", "homepage",
        "ホームページ", "support", "サポート", "update", "アップデート", "说明", "說明",
    ];

    private static readonly string[] Configuration = ["config", "setting", "setup", "設定", "环境设定", "環境設定", "设置", "option"];

    public static IReadOnlyList<InstallCandidate> Analyze(InstallSnapshot before, InstallSnapshot after, IInstallEnvironment environment, bool isWindowsHost)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(environment);
        var newDirectories = after.Directories.Where(d => !before.Directories.Contains(d)).ToList();
        var candidates = new List<InstallCandidate>();

        foreach (var shortcut in after.Shortcuts.Where(s => !before.Shortcuts.Contains(s)))
        {
            var title = Path.GetFileNameWithoutExtension(shortcut);
            if (ShellLinkReader.TryRead(shortcut) is not { TargetPath: { } target } link
                || environment.ToHostPath(target) is not { } executable
                || !IsProgram(executable)
                || IsUnwanted(title) || IsUnwanted(Path.GetFileNameWithoutExtension(executable)))
            {
                continue;
            }

            var score = 100 - (IsConfiguration(title) || IsConfiguration(Path.GetFileNameWithoutExtension(executable)) ? 50 : 0);
            candidates.Add(new InstallCandidate(executable, link.Arguments, title, RootOf(executable, newDirectories), InstallCandidateSource.Shortcut, score));
        }

        foreach (var (key, entry) in after.Uninstall.Where(kv => !before.Uninstall.ContainsKey(kv.Key)))
        {
            var title = entry.DisplayName ?? key;
            var directory = entry.InstallLocation is { } location ? environment.ToHostPath(location) : null;
            var icon = entry.DisplayIcon is { } displayIcon ? environment.ToHostPath(displayIcon.Split(',')[0].Trim('"')) : null;
            if (icon is not null && IsProgram(icon) && !IsUnwanted(Path.GetFileNameWithoutExtension(icon)))
            {
                candidates.Add(new InstallCandidate(icon, null, title, directory ?? RootOf(icon, newDirectories), InstallCandidateSource.Uninstall, 80));
            }
            else if (directory is not null && Directory.Exists(directory) && MainExecutableFinder.FindMain(directory, isWindowsHost) is { } main)
            {
                candidates.Add(new InstallCandidate(main.Path, null, title, directory, InstallCandidateSource.Uninstall, 70 + Math.Min(main.Score, 10) / 10));
            }
        }

        foreach (var directory in newDirectories)
        {
            foreach (var found in MainExecutableFinder.Find(directory, isWindowsHost).Where(c => c.Role != CandidateRole.Excluded).Take(5))
            {
                var penalty = found.Role == CandidateRole.Configuration ? 30 : 0;
                candidates.Add(new InstallCandidate(
                    found.Path, null, GameTitleGuesser.Guess(found.Path, directory), directory, InstallCandidateSource.NewDirectory, 40 - penalty + Math.Clamp(found.Score / 10, -10, 10)));
            }
        }

        // Shortcut titles beat file names; keep the best entry per executable.
        return candidates
            .GroupBy(c => c.Executable, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(g => g.MaxBy(c => c.Score)! with { Arguments = g.Select(c => c.Arguments).FirstOrDefault(a => a is not null) })
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static bool IsProgram(string path) =>
        File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".bat" or ".cmd";

    private static bool IsUnwanted(string name) => Unwanted.Any(u => name.Contains(u, StringComparison.OrdinalIgnoreCase));

    private static bool IsConfiguration(string name) => Configuration.Any(c => name.Contains(c, StringComparison.OrdinalIgnoreCase));

    private static string RootOf(string executable, IEnumerable<string> newDirectories)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return newDirectories.FirstOrDefault(d => executable.StartsWith(Path.TrimEndingDirectorySeparator(d) + Path.DirectorySeparatorChar, comparison))
               ?? Path.GetDirectoryName(executable)!;
    }
}

/// <summary>Snapshots of a Wine prefix: start menus and desktops, <c>system.reg</c>/<c>user.reg</c>, program folders.</summary>
public sealed class PrefixInstallEnvironment(string winePrefix) : IInstallEnvironment
{
    private static readonly string[] SkippedRootDirectories = ["windows", "users", "ProgramData", "Program Files", "Program Files (x86)", "vintner"];

    public string DriveC { get; } = Path.Combine(winePrefix, "drive_c");

    public InstallSnapshot Capture()
    {
        var shortcuts = new HashSet<string>(StringComparer.Ordinal);
        var menus = new List<string> { Path.Combine(DriveC, "ProgramData", "Microsoft", "Windows", "Start Menu") };
        var users = Path.Combine(DriveC, "users");
        if (Directory.Exists(users))
        {
            foreach (var user in Directory.EnumerateDirectories(users))
            {
                menus.Add(Path.Combine(user, "Desktop"));
                menus.Add(Path.Combine(user, "AppData", "Roaming", "Microsoft", "Windows", "Start Menu"));
            }
        }

        foreach (var menu in menus.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(menu, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                shortcuts.Add(file);
            }
        }

        var uninstall = new Dictionary<string, UninstallEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new[] { "system.reg", "user.reg" })
        {
            var path = Path.Combine(winePrefix, file);
            if (!File.Exists(path))
            {
                continue;
            }

            foreach (var entry in WineRegistry.Uninstall(WineRegistry.Parse(File.ReadAllText(path))))
            {
                uninstall[file + ":" + entry.Key] = entry;
            }
        }

        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in new[] { Path.Combine(DriveC, "Program Files"), Path.Combine(DriveC, "Program Files (x86)") }.Where(Directory.Exists))
        {
            directories.UnionWith(Directory.EnumerateDirectories(root));
        }

        if (Directory.Exists(DriveC))
        {
            directories.UnionWith(Directory.EnumerateDirectories(DriveC).Where(d => !SkippedRootDirectories.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)));
        }

        return new InstallSnapshot(shortcuts, uninstall, directories);
    }

    /// <summary>Resolves the drive through <c>dosdevices</c> and each segment case-insensitively.</summary>
    public string? ToHostPath(string windowsPath)
    {
        ArgumentNullException.ThrowIfNull(windowsPath);
        var path = windowsPath.Trim().Trim('"');
        if (path.Length < 3 || path[1] != ':' || !char.IsAsciiLetter(path[0]))
        {
            return null;
        }

        var drive = char.ToLowerInvariant(path[0]);
        string root;
        if (drive == 'c')
        {
            root = DriveC;
        }
        else
        {
            var link = new DirectoryInfo(Path.Combine(winePrefix, "dosdevices", drive + ":"));
            var target = link.LinkTarget;
            if (target is null)
            {
                return null;
            }

            root = Path.GetFullPath(Path.Combine(winePrefix, "dosdevices", target));
        }

        var current = root;
        foreach (var segment in path[2..].Split('\\', '/', StringSplitOptions.RemoveEmptyEntries))
        {
            var exact = Path.Combine(current, segment);
            if (File.Exists(exact) || Directory.Exists(exact))
            {
                current = exact;
                continue;
            }

            var match = Directory.Exists(current)
                ? Directory.EnumerateFileSystemEntries(current).FirstOrDefault(e => string.Equals(Path.GetFileName(e), segment, StringComparison.OrdinalIgnoreCase))
                : null;
            current = match ?? exact;
        }

        return current;
    }
}
