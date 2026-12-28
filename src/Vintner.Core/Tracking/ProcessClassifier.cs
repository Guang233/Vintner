namespace Vintner.Core.Tracking;

/// <summary>
/// Separates "the game is running" processes from infrastructure that may linger
/// without the game.
/// </summary>
public static partial class ProcessClassifier
{
    private static readonly HashSet<string> InfrastructureNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Wine / Proton
        "wineserver", "wine", "wine64", "wine-preloader", "wine64-preloader",
        "services.exe", "winedevice.exe", "plugplay.exe", "svchost.exe", "rpcss.exe", "explorer.exe",
        "conhost.exe", "tabtip.exe", "start.exe", "winedbg.exe", "rundll32.exe", "steam.exe",

        // Steam Linux Runtime / umu / Steam
        "pressure-vessel-wrap", "pressure-vessel-adverb", "pressure-vessel-launcher", "srt-bwrap", "bwrap",
        "steam-runtime-launcher-service", "reaper", "umu-run", "steamwebhelper", "steam",
        "steam-launch-wrapper", "srt-logger", "_v2-entry-point", "pv-adverb",

        // Wrappers that only live as long as their child
        "gamescope", "gamescopereaper", "gamemoded",

        // Windows locale emulators: start the target and exit
        "leproc.exe", "lrproc.exe", "ntleas.exe",
    };

    /// <summary>Normalizes a process name: file name of argv[0], accepting Windows and POSIX separators.</summary>
    public static string NormalizeName(string nameOrPath)
    {
        var s = nameOrPath.Trim().Trim('"');
        var slash = s.LastIndexOfAny(['/', '\\']);
        return slash >= 0 ? s[(slash + 1)..] : s;
    }

    public static bool IsInfrastructure(ProcessEntry process)
    {
        ArgumentNullException.ThrowIfNull(process);
        var name = NormalizeName(process.Name);
        if (InfrastructureNames.Contains(name))
        {
            return true;
        }

        if (process.CommandLine?.Contains(Launching.RunnerCommand.WaitScript, StringComparison.Ordinal) == true)
        {
            return true;
        }

        // umu-launcher runs as "python3 …/umu-run …", the Proton script as "python3 …/proton waitforexitandrun …":
        // neither is the game (a failed Proton start must not count as play time).
        return process.CommandLine is { } cmd
               && name.StartsWith("python", StringComparison.OrdinalIgnoreCase)
               && (cmd.Contains("umu", StringComparison.OrdinalIgnoreCase) || ProtonScript().IsMatch(cmd));
    }

    public static IEnumerable<ProcessEntry> GameProcesses(IEnumerable<ProcessEntry> processes) =>
        processes.Where(p => !IsInfrastructure(p));

    [System.Text.RegularExpressions.GeneratedRegex(@"/proton\s+(waitforexitandrun|waitforexit|run|runinprefix|getcompatpath|getnativepath)\b")]
    private static partial System.Text.RegularExpressions.Regex ProtonScript();
}
