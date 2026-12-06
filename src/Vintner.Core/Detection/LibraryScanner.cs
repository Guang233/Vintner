namespace Vintner.Core.Detection;

/// <summary>A game found by <see cref="LibraryScanner"/>.</summary>
public sealed record ScannedGame(DetectionResult Detection)
{
    /// <summary>Confident detections are pre-selected; the others need a look.</summary>
    public bool IsConfident => !Detection.NeedsConfirmation;
}

/// <summary>
/// Batch add (FR-LIB-05, docs/modules/01-library.md §2.1): finds games in the subfolders of a
/// folder such as <c>~/Games</c>. A subfolder that only groups several games (e.g. by
/// publisher) is searched one level deeper.
/// </summary>
public static class LibraryScanner
{
    private const int MaxDepth = 2;

    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "steamapps", "compatdata", "shadercache", "pfx", "drive_c", "dosdevices", "prefixes", "runners",
        "$RECYCLE.BIN", "System Volume Information", "lost+found", "node_modules",
    };

    /// <param name="known">Executables already in the library (skipped).</param>
    /// <param name="progress">Receives each folder as it is examined.</param>
    public static IReadOnlyList<ScannedGame> Scan(
        string root, bool isWindowsHost, IReadOnlySet<string> known, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(known);
        var found = new List<ScannedGame>();
        var seen = new HashSet<string>(isWindowsHost ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var directory in Children(root))
        {
            ScanDirectory(directory, 1, isWindowsHost, found, progress, cancellationToken);
        }

        // A folder of a single game.
        if (found.Count == 0 && GameDetector.Detect(root, isWindowsHost) is { IsSuccess: true, LooksLikeInstaller: false } single)
        {
            found.Add(new ScannedGame(single));
        }

        return found
            .Where(g => !known.Contains(g.Detection.MainExecutable!) && seen.Add(g.Detection.MainExecutable!))
            .OrderBy(g => g.Detection.SuggestedTitle, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void ScanDirectory(string directory, int depth, bool isWindowsHost, List<ScannedGame> found, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(directory);
        var detection = GameDetector.Detect(directory, isWindowsHost);
        if (!detection.IsSuccess)
        {
            if (detection.Problem == DetectionProblem.NoExecutableInDirectory && depth < MaxDepth)
            {
                foreach (var child in Children(directory))
                {
                    ScanDirectory(child, depth + 1, isWindowsHost, found, progress, cancellationToken);
                }
            }

            return;
        }

        // A folder grouping several games has no executable of its own but games in its subfolders.
        if (depth < MaxDepth && !HasTopLevelExecutable(directory))
        {
            var children = Children(directory)
                .Select(c => GameDetector.Detect(c, isWindowsHost))
                .Where(r => r is { IsSuccess: true, LooksLikeInstaller: false })
                .ToList();
            if (children.Count >= 2)
            {
                found.AddRange(children.Select(c => new ScannedGame(c)));
                return;
            }
        }

        if (!detection.LooksLikeInstaller)
        {
            found.Add(new ScannedGame(detection));
        }
    }

    private static bool HasTopLevelExecutable(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory).Any(f => ExecutableInspector.Inspect(f).Kind is not ExecutableKind.Unknown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Children(string directory)
    {
        string[] children;
        try
        {
            children = Directory.GetDirectories(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return children
            .Where(c => Path.GetFileName(c) is { } name && !name.StartsWith('.') && !Skipped.Contains(name))
            .Where(c => !new DirectoryInfo(c).Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Order(StringComparer.Ordinal);
    }
}
