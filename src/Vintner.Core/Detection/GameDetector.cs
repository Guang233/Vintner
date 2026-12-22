using Vintner.Core.Games;

namespace Vintner.Core.Detection;

public enum DetectionProblem
{
    None,
    NotFound,
    NotExecutable,

    /// <summary>A Linux binary/script selected on Windows.</summary>
    WrongPlatform,

    /// <summary>The directory contains no runnable executable.</summary>
    NoExecutableInDirectory,

    /// <summary>Installers are handled by the installation flow (M5).</summary>
    IsInstaller,

    /// <summary>Shortcut targets are resolved by the installation flow (M5).</summary>
    IsShortcut,
}

public sealed record DetectionResult
{
    public DetectionProblem Problem { get; init; }

    public GameKind Kind { get; init; }

    public string InstallDirectory { get; init; } = string.Empty;

    public string? MainExecutable { get; init; }

    public string SuggestedTitle { get; init; } = string.Empty;

    /// <summary>All ranked candidates (main candidates first).</summary>
    public IReadOnlyList<ExecutableCandidate> Candidates { get; init; } = [];

    /// <summary>Configuration tools found next to the main executable.</summary>
    public IReadOnlyList<string> ConfigurationTools { get; init; } = [];

    /// <summary>True when the choice of main executable is uncertain and should be confirmed.</summary>
    public bool NeedsConfirmation { get; init; }

    /// <summary>The file name suggests an installer (setup.exe) even though it is a regular PE.</summary>
    public bool LooksLikeInstaller { get; init; }

    public bool IsSuccess => Problem == DetectionProblem.None;
}

/// <summary>
/// Turns a user-selected file or directory into what is needed to add a game
/// (docs/modules/01-library.md §2).
/// </summary>
public static class GameDetector
{
    /// <summary>Minimum score lead of the best candidate over the second for automatic selection.</summary>
    public const double ConfidentLead = 25;

    public static DetectionResult Detect(string path, bool isWindowsHost)
    {
        if (Directory.Exists(path))
        {
            return DetectDirectory(Path.GetFullPath(path), isWindowsHost);
        }

        if (File.Exists(path))
        {
            return DetectFile(Path.GetFullPath(path), isWindowsHost);
        }

        return new DetectionResult { Problem = DetectionProblem.NotFound };
    }

    private static DetectionResult DetectFile(string file, bool isWindowsHost)
    {
        var info = ExecutableInspector.Inspect(file);
        switch (info.Kind)
        {
            case ExecutableKind.WindowsInstaller:
                return new DetectionResult { Problem = DetectionProblem.IsInstaller };
            case ExecutableKind.WindowsShortcut:
                return new DetectionResult { Problem = DetectionProblem.IsShortcut };
            case ExecutableKind.Unknown:
                return new DetectionResult { Problem = DetectionProblem.NotExecutable };
            case ExecutableKind.WindowsBatch when !isWindowsHost:
                // Batch files need cmd.exe from a runner on Linux.
                break;
            case ExecutableKind.Elf or ExecutableKind.AppImage or ExecutableKind.Script when isWindowsHost:
                return new DetectionResult { Problem = DetectionProblem.WrongPlatform };
        }

        var installDirectory = GameTitleGuesser.GuessInstallDirectory(file);
        var siblings = MainExecutableFinder.Find(installDirectory, isWindowsHost);
        var name = Path.GetFileNameWithoutExtension(file);

        return new DetectionResult
        {
            Kind = KindFor(info, isWindowsHost),
            InstallDirectory = installDirectory,
            MainExecutable = file,
            SuggestedTitle = GameTitleGuesser.Guess(file, installDirectory),
            Candidates = siblings,
            ConfigurationTools = ConfigurationTools(siblings, file),
            LooksLikeInstaller = LooksLikeInstaller(name),
        };
    }

    private static DetectionResult DetectDirectory(string directory, bool isWindowsHost)
    {
        var candidates = MainExecutableFinder.Find(directory, isWindowsHost);
        var mains = candidates.Where(c => c.Role == CandidateRole.Main).ToList();
        if (mains.Count == 0)
        {
            return new DetectionResult
            {
                Problem = DetectionProblem.NoExecutableInDirectory,
                InstallDirectory = directory,
                Candidates = candidates,
                SuggestedTitle = GameTitleGuesser.Guess(directory, directory),
            };
        }

        var best = mains[0];
        var confident = mains.Count == 1 || best.Score - mains[1].Score >= ConfidentLead;
        return new DetectionResult
        {
            Kind = KindFor(best.Info, isWindowsHost),
            InstallDirectory = directory,
            MainExecutable = best.Path,
            SuggestedTitle = GameTitleGuesser.Guess(best.Path, directory),
            Candidates = candidates,
            ConfigurationTools = ConfigurationTools(candidates, best.Path),
            NeedsConfirmation = !confident,
            LooksLikeInstaller = LooksLikeInstaller(Path.GetFileNameWithoutExtension(best.Path)),
        };
    }

    public static GameKind KindFor(ExecutableInfo info, bool isWindowsHost) =>
        info.IsWindows && !isWindowsHost ? GameKind.Translated : GameKind.Native;

    private static List<string> ConfigurationTools(IEnumerable<ExecutableCandidate> candidates, string main)
    {
        var mainDirectory = Path.GetDirectoryName(main);
        return candidates
            .Where(c => c.Role == CandidateRole.Configuration
                        && string.Equals(Path.GetDirectoryName(c.Path), mainDirectory, StringComparison.Ordinal))
            .Select(c => c.Path)
            .ToList();
    }

    internal static bool LooksLikeInstaller(string name) =>
        name.StartsWith("setup", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("install", StringComparison.OrdinalIgnoreCase)
        || name.Contains("installer", StringComparison.OrdinalIgnoreCase);
}
