using Microsoft.Extensions.Logging;
using Vintner.Core.Localization;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Processes;
using Vintner.Core.Settings;
using Vintner.Core.Steam;

namespace Vintner.Core.Runners;

/// <summary>Where runners and tools live; replaceable in tests.</summary>
public sealed record RunnerPaths
{
    public required string ManagedRoot { get; init; }

    public required string ToolsRoot { get; init; }

    public required string DownloadsDirectory { get; init; }

    /// <summary>Downloaded DXVK/VKD3D-Proton releases; defaults to <c>components</c> next to <see cref="ManagedRoot"/>.</summary>
    public string? ComponentsDirectory { get; init; }

    public string ComponentsRoot => ComponentsDirectory ?? Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(ManagedRoot)) ?? ManagedRoot, "components");

    public IReadOnlyList<string> SteamRootCandidates { get; init; } = [];

    public IReadOnlyList<string> SystemCompatibilityToolDirectories { get; init; } = [];

    /// <summary>PATH used for <c>wine</c>, <c>umu-run</c>, <c>winetricks</c> and wrappers; null = process PATH.</summary>
    public string? SearchPath { get; init; }

    /// <summary>Contents of <c>os-release</c>: on CachyOS its own Proton comes first (<see cref="RunnerRecommendation"/>).</summary>
    public string? OsRelease { get; init; }

    public static RunnerPaths ForLinux(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new RunnerPaths
        {
            ManagedRoot = Path.Combine(paths.DataDirectory, "runners"),
            OsRelease = RunnerRecommendation.ReadOsRelease(),
            ToolsRoot = Path.Combine(paths.DataDirectory, "tools"),
            ComponentsDirectory = Path.Combine(paths.DataDirectory, "components"),
            DownloadsDirectory = Path.Combine(paths.CacheDirectory, "downloads"),
            SteamRootCandidates = [.. SteamLocator.LinuxRootCandidates(home)],
            SystemCompatibilityToolDirectories =
            [
                "/usr/share/steam/compatibilitytools.d",
                "/usr/local/share/steam/compatibilitytools.d",
            ],
        };
    }
}

public enum ToolOrigin
{
    Missing,
    System,
    Managed,
}

/// <summary>Availability of an external tool (umu-run, winetricks, wrappers).</summary>
public sealed record ToolStatus(string Name, ToolOrigin Origin, string? Path)
{
    public bool IsAvailable => Path is not null;
}

/// <summary>
/// Runner discovery, default selection, downloads and tool management
/// (docs/modules/02-runners.md). Linux only.
/// </summary>
public sealed partial class RunnerService
{
    public const string UmuRepository = "Open-Wine-Components/umu-launcher";
    public const string WinetricksRepository = "Winetricks/winetricks";

    private readonly RunnerPaths _paths;
    private readonly ISettingsService _settings;
    private readonly IReleaseClient _releases;
    private readonly ILogger<RunnerService> _logger;
    private List<Runner> _runners = [];

    public RunnerService(RunnerPaths paths, ISettingsService settings, IReleaseClient releases, ILogger<RunnerService> logger)
    {
        _paths = paths;
        _settings = settings;
        _releases = releases;
        _logger = logger;
    }

    public RunnerPaths Paths => _paths;

    /// <summary>Where runners are downloaded to: the user's folder or the default one.</summary>
    public string ManagedRoot => _settings.Current.Runners.Directory ?? _paths.ManagedRoot;

    /// <summary>Everywhere Vintner has put runners, the current folder first.</summary>
    public IReadOnlyList<string> ManagedRoots =>
        [.. new[] { ManagedRoot, _paths.ManagedRoot }.Concat(_settings.Current.Runners.PastDirectories).Distinct(StringComparer.Ordinal)];

    /// <summary>Raised after <see cref="Refresh"/> (on the calling thread).</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<Runner> Runners => _runners;

    /// <summary>Downloaded DXVK / VKD3D-Proton / DXVK-NVAPI releases (docs/modules/02-runners.md §8).</summary>
    public IReadOnlyList<InstalledComponent> Components { get; private set; } = [];

    public IReadOnlyList<string> SteamRoots { get; private set; } = [];

    public IReadOnlyList<Runner> Refresh()
    {
        SteamRoots = SteamLocator.FindRoots(_paths.SteamRootCandidates);
        _runners = RunnerDiscovery.Discover(new RunnerDiscoveryOptions
        {
            ManagedRoots = ManagedRoots,
            SteamRoots = SteamRoots,
            SystemCompatibilityToolDirectories = _paths.SystemCompatibilityToolDirectories,
            CustomPaths = _settings.Current.Runners.CustomPaths,
            SystemWine = FindProgram("wine"),
        })
            .OrderBy(r => r.Type)
            .ThenBy(r => r.Family, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(r => r.Version, RunnerVersion.Comparer)
            .ToList();
        Components = ComponentLayout.Discover(_paths.ComponentsRoot);
        var count = _runners.Count;
        LogDiscovered(count);
        Changed?.Invoke(this, EventArgs.Empty);
        return _runners;
    }

    public Runner? Find(string id) => _runners.FirstOrDefault(r => r.Id == id);

    /// <summary>The global default runner: the configured reference, or the best installed runner.</summary>
    public Runner? DefaultRunner(RunnerType? type = null)
    {
        var configured = RunnerRef.Parse(_settings.Current.Runners.DefaultRunner);
        if (configured.Kind != RunnerRefKind.Default && ResolveExplicit(configured) is { } runner
                                                     && (type is null || runner.Type == type))
        {
            return runner;
        }

        return AutomaticDefault(type);
    }

    /// <summary>Resolves a reference; <c>default</c> resolves to <see cref="DefaultRunner"/>.</summary>
    public Runner? Resolve(RunnerRef reference, RunnerType? type = null) =>
        reference.Kind == RunnerRefKind.Default ? DefaultRunner(type) : ResolveExplicit(reference);

    /// <summary>Families that have at least one installed runner, for <c>latest:</c> references.</summary>
    public IReadOnlyList<(RunnerType Type, string Family)> InstalledFamilies() =>
        _runners.Select(r => (r.Type, r.Family)).Distinct().OrderBy(f => f.Type).ThenBy(f => f.Family, StringComparer.OrdinalIgnoreCase).ToList();

    public string? FindProgram(string name) => ExecutableLocator.FindInPath(name, _paths.SearchPath);

    public ToolStatus Umu()
    {
        if (FindProgram("umu-run") is { } system)
        {
            return new ToolStatus("umu-run", ToolOrigin.System, system);
        }

        var managed = Path.Combine(_paths.ToolsRoot, "umu", "umu-run");
        return File.Exists(managed)
            ? new ToolStatus("umu-run", ToolOrigin.Managed, managed)
            : new ToolStatus("umu-run", ToolOrigin.Missing, null);
    }

    public ToolStatus Winetricks()
    {
        if (FindProgram("winetricks") is { } system)
        {
            return new ToolStatus("winetricks", ToolOrigin.System, system);
        }

        var managed = Path.Combine(_paths.ToolsRoot, "winetricks");
        return File.Exists(managed)
            ? new ToolStatus("winetricks", ToolOrigin.Managed, managed)
            : new ToolStatus("winetricks", ToolOrigin.Missing, null);
    }

    public ToolStatus SystemTool(string name) =>
        FindProgram(name) is { } path ? new ToolStatus(name, ToolOrigin.System, path) : new ToolStatus(name, ToolOrigin.Missing, null);

    /// <summary>umu to use for Proton, honoring the setting; null runs Proton directly.</summary>
    public string? UmuForLaunch() => _settings.Current.Runners.UseUmu ? Umu().Path : null;

    public async Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(RunnerSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var all = await _releases.GetReleasesAsync(source.Repo, cancellationToken).ConfigureAwait(false);
        return all.Where(r => !r.IsPrerelease && source.Matches(r)).ToList();
    }

    /// <summary>Name of the directory an installed release would occupy (for "installed" badges).</summary>
    public bool IsInstalled(RunnerSource source, ReleaseInfo release, string variantId)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.FindAsset(release, variantId) is not { } asset)
        {
            return false;
        }

        var stem = RunnerSource.ArchiveStem(asset.Name);
        if (source.Component is { } kind)
        {
            return Components.Any(c => c.Kind == kind
                                       && (string.Equals(Path.GetFileName(c.Path), stem, StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(c.Version, release.Tag.TrimStart('v'), StringComparison.OrdinalIgnoreCase)));
        }

        return _runners.Any(r => r.Type == source.Type
                                 && (string.Equals(Path.GetFileName(r.Path), stem, StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(Path.GetFileName(r.Path), release.Tag, StringComparison.OrdinalIgnoreCase)));
    }

    public async Task AddCustomAsync(string directory)
    {
        if (RunnerDiscovery.TryProton(directory, RunnerOrigin.Custom) is null && RunnerDiscovery.TryWine(directory, RunnerOrigin.Custom) is null)
        {
            throw new RunnerException(LocalizableText.Of("Runner.Error.NotARunner", ("path", directory)));
        }

        await _settings.UpdateAsync(s => s with
        {
            Runners = s.Runners with { CustomPaths = [.. s.Runners.CustomPaths.Where(p => p != directory), directory] },
        }).ConfigureAwait(false);
        Refresh();
    }

    /// <summary>Deletes a managed runner, or forgets a custom one (its files are kept).</summary>
    public async Task DeleteAsync(Runner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        switch (runner.Origin)
        {
            case RunnerOrigin.Managed:
                if (!ManagedRoots.Any(root => Path.GetFullPath(runner.Path).StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                {
                    throw new InvalidOperationException($"Refusing to delete {runner.Path}: outside {string.Join(", ", ManagedRoots)}.");
                }

                await Task.Run(() => DeleteTree(runner.Path)).ConfigureAwait(false);
                break;
            case RunnerOrigin.Custom:
                await _settings.UpdateAsync(s => s with
                {
                    Runners = s.Runners with { CustomPaths = [.. s.Runners.CustomPaths.Where(p => p != runner.Path)] },
                }).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException("Only managed and custom runners can be removed.");
        }

        var id = runner.Id;
        LogDeleted(id);
        Refresh();
    }

    /// <summary>Deletes a downloaded component; prefixes keep the DLLs they already have.</summary>
    public async Task DeleteComponentAsync(InstalledComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var root = Path.GetFullPath(_paths.ComponentsRoot) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(component.Path).StartsWith(root, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Refusing to delete {component.Path}: outside {root}.");
        }

        await Task.Run(() => DeleteTree(component.Path)).ConfigureAwait(false);
        var name = component.DisplayName;
        LogComponentDeleted(name);
        Refresh();
    }

    public Task SetDefaultAsync(RunnerRef reference) =>
        _settings.UpdateAsync(s => s with
        {
            Runners = s.Runners with { DefaultRunner = reference.Kind == RunnerRefKind.Default ? null : reference.ToString() },
        });

    /// <summary>Removes leftovers of interrupted installs (docs/modules/02-runners.md §4).</summary>
    public void CleanupStaleFiles(DateTimeOffset now)
    {
        foreach (var dir in ManagedRoots.SelectMany(root => new[] { Path.Combine(root, "proton"), Path.Combine(root, "wine") }))
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var staging in Directory.GetDirectories(dir, ".staging-*"))
            {
                TryDelete(staging);
            }
        }

        if (Directory.Exists(_paths.DownloadsDirectory))
        {
            foreach (var part in Directory.GetFiles(_paths.DownloadsDirectory, "*.part"))
            {
                if (now - File.GetLastWriteTimeUtc(part) > TimeSpan.FromDays(7))
                {
                    TryDelete(part);
                }
            }
        }
    }

    private Runner? ResolveExplicit(RunnerRef reference) => reference.Kind switch
    {
        RunnerRefKind.Exact => Find(reference.Value),
        RunnerRefKind.Latest => _runners
            .Where(r => string.Equals(r.Family, reference.Value, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.Version, RunnerVersion.Comparer)
            .FirstOrDefault(),
        _ => null,
    };

    /// <summary>
    /// The runner the onboarding recommends (Proton-CachyOS on CachyOS, GE-Proton elsewhere), then the
    /// other of the two, then any other Proton, then Wine.
    /// </summary>
    private Runner? AutomaticDefault(RunnerType? type)
    {
        var (first, second) = RunnerRecommendation.IsCachyOs(_paths.OsRelease) ? ("Proton-CachyOS", "GE-Proton") : ("GE-Proton", "Proton-CachyOS");
        int Rank(Runner r) => r.Family switch
        {
            _ when r.Family == first => 0,
            _ when r.Family == second => 1,
            "Valve-Proton" => 3,
            _ => r.Type == RunnerType.Proton ? 2 : 4,
        };

        return _runners
            .Where(r => type is null || r.Type == type)
            .Where(r => !r.DisplayName.Contains("Experimental", StringComparison.OrdinalIgnoreCase))
            .OrderBy(Rank)
            .ThenByDescending(r => r.Version, RunnerVersion.Comparer)
            .FirstOrDefault()
            ?? _runners.FirstOrDefault(r => type is null || r.Type == type);
    }

    internal static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        // Symbolic links must be removed without following them.
        var info = new DirectoryInfo(path);
        if (info.LinkTarget is not null)
        {
            info.Delete();
            return;
        }

        Directory.Delete(path, recursive: true);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                DeleteTree(path);
            }
            else
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Discovered {Count} runners")]
    private partial void LogDiscovered(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed runner {RunnerId}")]
    private partial void LogDeleted(string runnerId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed component {Component}")]
    private partial void LogComponentDeleted(string component);
}

/// <summary>A runner operation failed with a user-facing message.</summary>
public sealed class RunnerException : Exception, IHasUserMessage
{
    public RunnerException()
    {
    }

    public RunnerException(string message)
        : base(message)
    {
    }

    public RunnerException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public RunnerException(LocalizableText userMessage, Exception? innerException = null)
        : base(userMessage?.Key, innerException)
    {
        UserMessage = userMessage;
    }

    public LocalizableText? UserMessage { get; }
}
