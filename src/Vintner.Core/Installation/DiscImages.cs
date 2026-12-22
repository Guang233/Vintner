namespace Vintner.Core.Installation;

/// <summary>What is on a disc image (docs/modules/04-installation.md §5).</summary>
public sealed record DiscInspection
{
    /// <summary>The volume label; installers with several discs check it.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>Every file, with <c>/</c> separators.</summary>
    public required IReadOnlyList<string> Files { get; init; }

    public long TotalSize { get; init; }

    /// <summary>Programs that may install the game, best first; empty when the disc holds the game itself.</summary>
    public IReadOnlyList<string> Installers { get; init; } = [];
}

/// <summary>Reads data discs from image files without mounting them, which would need administrator rights.</summary>
public interface IDiscImageService
{
    /// <summary>Whether this is an image of a data disc (iso, mdf, img, bin, or the mds or cue next to one).</summary>
    bool IsDiscImage(string path);

    /// <exception cref="InvalidDataException">Not a readable data disc.</exception>
    Task<DiscInspection> InspectAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Copies every file into <paramref name="destination"/>; names escaping it are rejected.</summary>
    /// <exception cref="InvalidDataException">Damaged image or unsafe name.</exception>
    Task ExtractAsync(string path, string destination, IProgress<double>? progress, CancellationToken cancellationToken = default);
}

/// <summary>Picks the program that installs the game from a disc's file list.</summary>
public static class DiscInstallers
{
    private static readonly string[] JapaneseNames = ["インストール", "インストーラ", "セットアップ"];

    /// <param name="files">Paths on the disc, with <c>/</c> separators.</param>
    /// <param name="autorun">The contents of <c>autorun.inf</c>.</param>
    public static IReadOnlyList<string> Find(IReadOnlyList<string> files, string? autorun)
    {
        ArgumentNullException.ThrowIfNull(files);
        var programs = files.Where(f => IsProgram(f) && f.Count(c => c == '/') <= 1).ToList();
        var started = AutorunProgram(autorun) is { } name ? files.FirstOrDefault(f => f.Equals(name, StringComparison.OrdinalIgnoreCase)) : null;

        // The installer itself comes before an autorun menu: menus often need Flash or Internet Explorer.
        var installers = programs.Where(IsInstaller).ToList();
        if (installers.Count == 0 && started is null)
        {
            return [];
        }

        return
        [
            .. installers.Where(IsRoot).OrderBy(Rank).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Concat(started is null ? [] : [started])
                .Concat(installers.Where(f => !IsRoot(f)).OrderBy(Rank).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
                .Concat(programs.Where(IsRoot))
                .Distinct(),
        ];
    }

    /// <summary>The program of an <c>open=</c> or <c>shellexecute=</c> line, without its arguments.</summary>
    internal static string? AutorunProgram(string? autorun)
    {
        foreach (var line in (autorun ?? string.Empty).Split('\n'))
        {
            var parts = line.Split('=', 2);
            if (parts.Length != 2 || parts[0].Trim().ToLowerInvariant() is not ("open" or "shellexecute"))
            {
                continue;
            }

            var command = parts[1].Trim();
            var program = command.StartsWith('"') ? command.Trim('"').Split('"')[0] : command;
            var end = program.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end > 0)
            {
                program = program[..(end + 4)].Replace('\\', '/');
                return program.StartsWith("./", StringComparison.Ordinal) ? program[2..] : program.TrimStart('/');
            }
        }

        return null;
    }

    private static bool IsRoot(string file) => !file.Contains('/', StringComparison.Ordinal);

    private static bool IsProgram(string file) =>
        file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);

    private static bool IsInstaller(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        return Detection.GameDetector.LooksLikeInstaller(name) || JapaneseNames.Any(name.Contains)
               || file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>setup.exe, other installers, then packages (usually started by a setup.exe).</summary>
    private static int Rank(string file) =>
        Path.GetFileName(file).Equals("setup.exe", StringComparison.OrdinalIgnoreCase) ? 0
        : file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
}
