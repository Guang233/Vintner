using Vintner.Core.Launching;
using Vintner.Core.Runners;

namespace Vintner.Core.Prefixes;

/// <summary>A Wine/Proton prefix (docs/03-data-model.md §2.5, docs/modules/03-prefix.md).</summary>
public sealed class Prefix
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    /// <summary>Prefix directory (<c>WINEPREFIX</c>; for direct Proton the real prefix is <c>pfx/</c> inside).</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Proton and Wine prefixes are not interchangeable.</summary>
    public RunnerType RunnerType { get; set; }

    /// <summary>Stored form of <see cref="Runners.RunnerRef"/>.</summary>
    public string RunnerRef { get; set; } = Runners.RunnerRef.DefaultText;

    /// <summary>The runner used most recently (to warn about downgrades).</summary>
    public string? LastRunnerId { get; set; }

    /// <summary>Shared prefixes can be used by several games; dedicated ones belong to one game.</summary>
    public bool IsShared { get; set; }

    /// <summary>The game a dedicated prefix was created for.</summary>
    public Guid? OwnerGameId { get; set; }

    /// <summary>Registered from outside Vintner (e.g. a Steam compatdata); never deleted by Vintner.</summary>
    public bool IsExternal { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Id of the last template applied (docs/modules/03-prefix.md §4), or null.</summary>
    public string? TemplateId { get; set; }

    /// <summary>Font files Vintner copied into <c>windows/Fonts</c>.</summary>
    public List<string> InstalledFonts { get; set; } = [];

    /// <summary>Windows font name → replacement family written to the prefix registry.</summary>
    public Dictionary<string, string> FontReplacements { get; set; } = [];

    /// <summary>DXVK and similar copied into a Wine prefix (docs/modules/02-runners.md §8).</summary>
    public List<PrefixComponent> Components { get; set; } = [];

    /// <summary>Prefix-level launch settings (between runner and game).</summary>
    public LaunchSettings Settings { get; set; } = new();

    public RunnerRef ParsedRunnerRef => Runners.RunnerRef.Parse(RunnerRef);
}

/// <summary>Locates the actual Wine prefix inside a prefix directory (docs/modules/03-prefix.md §2).</summary>
public static class PrefixLayout
{
    /// <summary>The directory containing <c>drive_c</c>, or null when the prefix was never created.</summary>
    public static string? WinePrefix(string path)
    {
        if (Directory.Exists(System.IO.Path.Combine(path, "drive_c")))
        {
            return path;
        }

        var pfx = System.IO.Path.Combine(path, "pfx");
        return Directory.Exists(System.IO.Path.Combine(pfx, "drive_c")) ? pfx : null;
    }

    public static bool IsInitialized(string path) => WinePrefix(path) is not null;

    public static string? DriveC(string path) => WinePrefix(path) is { } p ? System.IO.Path.Combine(p, "drive_c") : null;

    /// <summary>The Windows user's folder: Proton's user is <c>steamuser</c>, Wine's has the name of the Linux user.</summary>
    public static string? UserDirectory(string? driveC)
    {
        if (driveC is null || System.IO.Path.Combine(driveC, "users") is var users && !Directory.Exists(users))
        {
            return null;
        }

        return new[] { "steamuser", Environment.UserName }.Select(n => System.IO.Path.Combine(users, n)).FirstOrDefault(Directory.Exists)
               ?? Directory.EnumerateDirectories(users).Order(StringComparer.Ordinal).FirstOrDefault(d => System.IO.Path.GetFileName(d) != "Public");
    }

    /// <summary>Verbs recorded in <c>winetricks.log</c> (also written when winetricks runs outside Vintner).</summary>
    public static IReadOnlyList<string> InstalledVerbs(string path)
    {
        var prefix = WinePrefix(path);
        if (prefix is null)
        {
            return [];
        }

        var log = System.IO.Path.Combine(prefix, "winetricks.log");
        try
        {
            return File.Exists(log) ? ParseWinetricksLog(File.ReadAllText(log)) : [];
        }
        catch (IOException)
        {
            return [];
        }
    }

    public static IReadOnlyList<string> ParseWinetricksLog(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var verbs = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();

            // Settings such as "win10" or "renderer=vulkan" are logged too; keep them, they are verbs as well.
            if (line.Length == 0 || line.StartsWith('#') || line.Contains(' ', StringComparison.Ordinal))
            {
                continue;
            }

            if (seen.Add(line))
            {
                verbs.Add(line);
            }
        }

        return verbs;
    }
}

public interface IPrefixRepository
{
    Task<IReadOnlyList<Prefix>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Prefix?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Prefix prefix, CancellationToken cancellationToken = default);

    Task UpdateAsync(Prefix prefix, CancellationToken cancellationToken = default);

    /// <summary>Deletes the record; games referencing it lose their prefix.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Number of games per prefix id.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountGamesAsync(CancellationToken cancellationToken = default);
}
