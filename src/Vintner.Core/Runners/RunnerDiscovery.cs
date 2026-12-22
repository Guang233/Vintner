using System.Text.Json;
using Vintner.Core.Steam;

namespace Vintner.Core.Runners;

/// <summary>Where to look for runners. Built per platform; tests use fake directory trees.</summary>
public sealed record RunnerDiscoveryOptions
{
    /// <summary>Vintner's own directories (<c>&lt;data&gt;/runners</c>), each with <c>proton/</c> and <c>wine/</c>.</summary>
    public required IReadOnlyList<string> ManagedRoots { get; init; }

    public IReadOnlyList<string> SteamRoots { get; init; } = [];

    /// <summary>System-wide <c>compatibilitytools.d</c> directories.</summary>
    public IReadOnlyList<string> SystemCompatibilityToolDirectories { get; init; } = [];

    public IReadOnlyList<string> CustomPaths { get; init; } = [];

    /// <summary>Path of <c>wine</c> from PATH, or null.</summary>
    public string? SystemWine { get; init; }
}

/// <summary>Scans the file system for installed runners (docs/modules/02-runners.md §2).</summary>
public static class RunnerDiscovery
{
    public const string InstalledMarker = ".vintner-installed";
    public const string SystemWineId = "wine:system";

    public static IReadOnlyList<Runner> Discover(RunnerDiscoveryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var found = new List<Runner>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(Runner? runner)
        {
            // The same build in two of Vintner's folders is listed once, the current folder's.
            if (runner is not null && runner.Origin == RunnerOrigin.Managed && found.Any(r => r.Id == runner.Id))
            {
                return;
            }

            if (runner is not null && seen.Add(runner.Path.Length == 0 ? runner.Id : SteamLocator.RealPath(runner.Path)))
            {
                found.Add(runner);
            }
        }

        // Managed first so that duplicates (symlinked into Steam) are attributed to Vintner.
        foreach (var dir in options.ManagedRoots.SelectMany(root => Subdirectories(Path.Combine(root, "proton"))))
        {
            if (File.Exists(Path.Combine(dir, InstalledMarker)))
            {
                Add(TryProton(dir, RunnerOrigin.Managed));
            }
        }

        foreach (var dir in options.ManagedRoots.SelectMany(root => Subdirectories(Path.Combine(root, "wine"))))
        {
            if (File.Exists(Path.Combine(dir, InstalledMarker)))
            {
                Add(TryWine(dir, RunnerOrigin.Managed));
            }
        }

        foreach (var root in options.SteamRoots)
        {
            foreach (var dir in Subdirectories(Path.Combine(root, "compatibilitytools.d")))
            {
                Add(TryProton(dir, RunnerOrigin.Steam));
            }

            foreach (var library in SteamLocator.LibraryFolders(root))
            {
                foreach (var dir in Subdirectories(Path.Combine(library, "steamapps", "common")))
                {
                    if (Path.GetFileName(dir).StartsWith("Proton", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(TryProton(dir, RunnerOrigin.Steam));
                    }
                }
            }
        }

        foreach (var system in options.SystemCompatibilityToolDirectories)
        {
            foreach (var dir in Subdirectories(system))
            {
                Add(TryProton(dir, RunnerOrigin.System));
            }
        }

        foreach (var custom in options.CustomPaths)
        {
            Add(TryProton(custom, RunnerOrigin.Custom) ?? TryWine(custom, RunnerOrigin.Custom));
        }

        if (options.SystemWine is { } wine)
        {
            var wineServer = Path.Combine(Path.GetDirectoryName(wine) ?? "/usr/bin", "wineserver");
            Add(new Runner
            {
                Id = SystemWineId,
                Type = RunnerType.Wine,
                Family = "Wine",
                DisplayName = "Wine (system)",
                Version = string.Empty,
                Path = string.Empty,
                Origin = RunnerOrigin.System,
                Executable = wine,
                WineServer = File.Exists(wineServer) ? wineServer : null,
                WineBinary = wine,
            });
        }

        return found;
    }

    /// <summary>Recognizes a Proton build: a directory with a <c>proton</c> script.</summary>
    public static Runner? TryProton(string dir, RunnerOrigin origin)
    {
        var script = Path.Combine(dir, "proton");
        if (!File.Exists(script))
        {
            return null;
        }

        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
        var displayName = ReadDisplayName(dir) ?? name;
        var files = Directory.Exists(Path.Combine(dir, "files")) ? "files" : "dist";
        var version = ReadBuildName(dir) ?? name;
        var family = RunnerVersion.DetectFamily(RunnerType.Proton, name);
        return new Runner
        {
            Id = Runner.MakeId(RunnerType.Proton, origin, name),
            Type = RunnerType.Proton,
            Family = family == "Proton" ? RunnerVersion.DetectFamily(RunnerType.Proton, version) : family,
            DisplayName = displayName,
            Version = version,
            Path = dir,
            Origin = origin,
            Executable = script,
            WineBinary = Path.Combine(dir, files, "bin", "wine"),
            WineServer = Path.Combine(dir, files, "bin", "wineserver"),
        };
    }

    /// <summary>Recognizes a Wine build: a directory with <c>bin/wine</c>.</summary>
    public static Runner? TryWine(string dir, RunnerOrigin origin)
    {
        var wine = Path.Combine(dir, "bin", "wine");
        if (!File.Exists(wine))
        {
            return null;
        }

        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
        return new Runner
        {
            Id = Runner.MakeId(RunnerType.Wine, origin, name),
            Type = RunnerType.Wine,
            Family = RunnerVersion.DetectFamily(RunnerType.Wine, name),
            DisplayName = name,
            Version = name,
            Path = dir,
            Origin = origin,
            Executable = wine,
            WineBinary = wine,
            WineServer = Path.Combine(dir, "bin", "wineserver"),
        };
    }

    /// <summary>
    /// The build a Proton directory holds, from its <c>version</c> file (<c>&lt;timestamp&gt; &lt;name&gt;</c>,
    /// as in <c>1787951532 GE-Proton11-6</c>). Tools that keep a self-updating copy name the
    /// directory <c>Proton-GE Latest</c>: without this the newest build would order as the oldest.
    /// </summary>
    internal static string? ReadBuildName(string dir)
    {
        try
        {
            var path = Path.Combine(dir, "version");
            if (!File.Exists(path))
            {
                return null;
            }

            using var reader = new StreamReader(path);
            var parts = reader.ReadLine()?.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return parts is [_, var build] && build.Length > 0 ? build : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>What Vintner downloaded into a directory; null for anything else (or a marker without details).</summary>
    internal static RunnerMarker? ReadMarker(string dir)
    {
        try
        {
            var path = Path.Combine(dir, InstalledMarker);
            return File.Exists(path)
                   && JsonSerializer.Deserialize<RunnerMarker>(File.ReadAllText(path)) is { Source.Length: > 0, Tag.Length: > 0 } marker
                ? marker
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string? ReadDisplayName(string dir)
    {
        var vdf = KeyValues.TryParseFile(Path.Combine(dir, "compatibilitytool.vdf"));
        var tools = vdf?["compatibilitytools"]?["compat_tools"];
        return tools?.Children.Select(t => t.GetString("display_name")).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
    }

    private static string[] Subdirectories(string dir)
    {
        try
        {
            return Directory.Exists(dir) ? Directory.GetDirectories(dir).Order(StringComparer.Ordinal).ToArray() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>The contents of <see cref="RunnerDiscovery.InstalledMarker"/>.</summary>
internal sealed record RunnerMarker(string Source, string Tag, string Variant, string Asset, DateTimeOffset InstalledAt);
