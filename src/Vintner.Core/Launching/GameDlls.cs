namespace Vintner.Core.Launching;

/// <summary>
/// DLLs that translation patches, plugin loaders and fixes put next to a game's executable so
/// Windows loads them in place of its own (Senren Banka's Chinese release loads its scripts with a
/// <c>version.dll</c>). Wine prefers its built-in copy of these system DLLs, so without an
/// override the patch never runs. Graphics DLLs (d3d9, dxgi, …) are left alone: DXVK provides them.
/// </summary>
public static class GameDlls
{
    public const string Variable = "WINEDLLOVERRIDES";

    /// <summary>System DLLs found standing in for the real one next to games.</summary>
    public static readonly IReadOnlyList<string> Proxies = ["version", "winmm", "dinput8", "dsound", "winhttp"];

    /// <summary>The proxy DLLs in <paramref name="directory"/> (any case), by name without extension.</summary>
    public static IReadOnlyList<string> Find(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        try
        {
            // Any case: "*.dll" would miss VERSION.DLL on Linux.
            var files = Directory.EnumerateFiles(directory)
                .Where(f => Path.GetExtension(f).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileNameWithoutExtension).OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Proxies.Where(files.Contains).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// <paramref name="current"/> with <c>dll=n,b</c> (native first, Wine's own if the game's
    /// fails) for each DLL it does not mention yet; null when nothing is added. What the user set
    /// for a DLL wins.
    /// </summary>
    public static string? Merge(string? current, IReadOnlyList<string> dlls)
    {
        ArgumentNullException.ThrowIfNull(dlls);
        var mentioned = (current ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(entry => entry.Split('=')[0].Split(',', StringSplitOptions.TrimEntries))
            .Select(name => name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = dlls.Where(d => !mentioned.Contains(d)).ToList();
        if (added.Count == 0)
        {
            return null;
        }

        var entry = string.Join(',', added) + "=n,b";
        return string.IsNullOrWhiteSpace(current) ? entry : current.TrimEnd(';') + ";" + entry;
    }
}
