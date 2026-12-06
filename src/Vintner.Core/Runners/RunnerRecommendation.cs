namespace Vintner.Core.Runners;

/// <summary>
/// The runner suggested to new users (docs/06-ui-design.md §4.12): Proton-CachyOS on CachyOS,
/// GE-Proton elsewhere.
/// </summary>
public static class RunnerRecommendation
{
    public const string GeProtonId = "ge-proton";
    public const string CachyOsProtonId = "proton-cachyos";

    public static string? ReadOsRelease()
    {
        foreach (var path in new[] { "/etc/os-release", "/usr/lib/os-release" })
        {
            if (File.Exists(path))
            {
                try
                {
                    return File.ReadAllText(path);
                }
                catch (IOException)
                {
                    return null;
                }
                catch (UnauthorizedAccessException)
                {
                    return null;
                }
            }
        }

        return null;
    }

    /// <summary>Whether <c>os-release</c> describes CachyOS (<c>ID</c> or <c>ID_LIKE</c>).</summary>
    public static bool IsCachyOs(string? osRelease)
    {
        if (osRelease is null)
        {
            return false;
        }

        foreach (var line in osRelease.Split('\n'))
        {
            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            if (key is "ID" or "ID_LIKE")
            {
                var values = line[(separator + 1)..].Trim().Trim('"', '\'').Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (values.Any(v => v.Equals("cachyos", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static RunnerSource? Recommended(IEnumerable<RunnerSource> sources, string? osRelease)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var id = IsCachyOs(osRelease) ? CachyOsProtonId : GeProtonId;
        return sources.FirstOrDefault(s => s.Id == id) ?? sources.FirstOrDefault(s => s.Id == GeProtonId);
    }
}
