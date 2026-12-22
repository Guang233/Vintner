using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Vintner.Core.Net;
using Vintner.Core.Settings;

namespace Vintner.Core.Runners;

/// <summary>A newer build of something installed.</summary>
/// <param name="Installed">Name of the newest build installed so far.</param>
public sealed record RunnerUpdate(RunnerSource Source, ReleaseInfo Release, string Variant, string Installed)
{
    /// <summary>Identifies the release, to announce it only once.</summary>
    public string Key => $"{Source.Id}:{Release.Tag}";
}

/// <summary>
/// Compares the installed runners and components with the newest releases of their projects
/// (docs/modules/02-runners.md §5.1). It only reports: installing is the user's choice.
/// </summary>
public sealed partial class RunnerUpdateService : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private readonly RunnerService _runners;
    private readonly ISettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<RunnerUpdateService> _logger;
    private readonly SemaphoreSlim _checking = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private volatile IReadOnlyDictionary<string, IReadOnlyList<ReleaseInfo>> _releases = new Dictionary<string, IReadOnlyList<ReleaseInfo>>();

    public RunnerUpdateService(RunnerService runners, ISettingsService settings, TimeProvider time, ILogger<RunnerUpdateService> logger)
    {
        ArgumentNullException.ThrowIfNull(runners);
        _runners = runners;
        _settings = settings;
        _time = time;
        _logger = logger;
        _runners.Changed += OnRunnersChanged;
    }

    /// <summary>Raised when <see cref="Updates"/> was computed again, on any thread.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<RunnerUpdate> Updates { get; private set; } = [];

    /// <summary>Checks shortly after the start and then daily, while the setting is on.</summary>
    public void Start() => _ = Task.Run(async () =>
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), _time, _stop.Token).ConfigureAwait(false);
            while (true)
            {
                if (_settings.Current.Runners.CheckUpdates)
                {
                    await CheckAsync(_stop.Token).ConfigureAwait(false);
                }

                await Task.Delay(Interval, _time, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Vintner is closing.
        }
        catch (Exception ex)
        {
            LogStopped(ex);
        }
    });

    /// <returns>The first failure when a project could not be asked; the others are still compared.</returns>
    public async Task<Exception?> CheckAsync(CancellationToken cancellationToken = default)
    {
        await _checking.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _runners.Refresh();
            var releases = new Dictionary<string, IReadOnlyList<ReleaseInfo>>(_releases);
            Exception? failure = null;
            foreach (var source in RunnerSources.All.Where(s => !s.Deprecated && InstalledOf(s).Any(i => i.CanUpdate)))
            {
                try
                {
                    releases[source.Id] = await _runners.GetReleasesAsync(source, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException or RunnerException or JsonException or IOException
                                           || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
                {
                    var family = source.Family;
                    LogFailed(ex, family);
                    failure ??= ex;
                }
            }

            _releases = releases;
            Compute();
            var found = string.Join(", ", Updates.Select(u => $"{u.Release.Tag} (installed: {u.Installed})"));
            LogChecked(found.Length > 0 ? found : "none");
            return failure;
        }
        finally
        {
            _checking.Release();
        }
    }

    /// <summary>Updates not announced before; they are remembered as announced.</summary>
    public async Task<IReadOnlyList<RunnerUpdate>> TakeUnannouncedAsync()
    {
        var updates = Updates;
        var known = _settings.Current.Runners.AnnouncedUpdates;
        var fresh = updates.Where(u => !known.Contains(u.Key)).ToList();
        if (fresh.Count > 0)
        {
            // Only the current ones are kept, so the list does not grow.
            await _settings.UpdateAsync(s => s with
            {
                Runners = s.Runners with { AnnouncedUpdates = [.. updates.Select(u => u.Key)] },
            }).ConfigureAwait(false);
        }

        return fresh;
    }

    /// <summary>
    /// True when <paramref name="tag"/> is a later version than <paramref name="installed"/>. Only the
    /// numbers count, without the CPU suffix of directory names (<c>-x86_64_v3</c>).
    /// </summary>
    internal static bool IsNewer(string tag, string installed) => CompareVersions(tag, installed) > 0;

    public void Dispose()
    {
        _runners.Changed -= OnRunnersChanged;
        _stop.Cancel();
        _stop.Dispose();
        _checking.Dispose();
    }

    private void OnRunnersChanged(object? sender, EventArgs e) => Compute();

    private void Compute()
    {
        var releases = _releases;
        var updates = new List<RunnerUpdate>();
        foreach (var source in RunnerSources.All)
        {
            if (releases.TryGetValue(source.Id, out var available) && Find(source, available) is { } update)
            {
                updates.Add(update);
            }
        }

        Updates = updates;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private RunnerUpdate? Find(RunnerSource source, IReadOnlyList<ReleaseInfo> releases)
    {
        var installed = InstalledOf(source).ToList();
        if (!installed.Any(i => i.CanUpdate))
        {
            return null;
        }

        var newest = installed.OrderByDescending(i => i.Versions[0], Comparer<string>.Create(CompareVersions)).First();
        var variant = source.Variants.FirstOrDefault(v => v.Id == newest.Variant)
                      ?? source.RecommendedVariant(RunnerSources.SupportsX86V3);
        if (variant is null)
        {
            return null;
        }

        var latest = releases
            .Where(r => source.FindAsset(r, variant.Id) is not null)
            .OrderByDescending(r => r.Tag, Comparer<string>.Create(CompareVersions))
            .FirstOrDefault();
        return latest is not null
               && !_runners.IsInstalled(source, latest, variant.Id)
               && installed.All(i => i.Versions.All(v => IsNewer(latest.Tag, v)))
            ? new RunnerUpdate(source, latest, variant.Id, newest.Name)
            : null;
    }

    /// <summary>What is installed from a source: by the install marker, else by family.</summary>
    private IEnumerable<Installed> InstalledOf(RunnerSource source)
    {
        if (source.Component is { } kind)
        {
            return _runners.Components.Where(c => c.Kind == kind).Select(c => new Installed(c.DisplayName, [c.Version], null, true));
        }

        return _runners.Runners
            .Where(r => r.Type == source.Type && r.Path.Length > 0)
            .Select(r => (Runner: r, Marker: RunnerDiscovery.ReadMarker(r.Path)))
            .Where(r => r.Marker is { } marker ? marker.Source == source.Id : r.Runner.Family == source.Family)
            .Select(r => new Installed(
                r.Runner.Version,
                // A fork's version file may name the build it is based on: the directory name counts too.
                r.Marker is { } marker ? [marker.Tag] : [r.Runner.Version, Path.GetFileName(r.Runner.Path)],
                r.Marker?.Variant,
                // Distribution packages are updated by the package manager.
                r.Runner.Origin != RunnerOrigin.System));
    }

    private static int CompareVersions(string? a, string? b)
    {
        var x = Numbers(a);
        var y = Numbers(b);
        for (var i = 0; i < Math.Max(x.Count, y.Count); i++)
        {
            var c = (i < x.Count ? x[i] : 0).CompareTo(i < y.Count ? y[i] : 0);
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }

    private static List<long> Numbers(string? name) =>
        Digits().Matches(Architecture().Replace(name ?? string.Empty, string.Empty))
            .Select(m => long.TryParse(m.ValueSpan, out var n) ? n : long.MaxValue)
            .ToList();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"x86[_-]64([_-]v\d)?|amd64|wow64", RegexOptions.IgnoreCase)]
    private static partial Regex Architecture();

    private sealed record Installed(string Name, IReadOnlyList<string> Versions, string? Variant, bool CanUpdate);

    [LoggerMessage(Level = LogLevel.Information, Message = "Runner update check finished; newer builds: {Updates}")]
    private partial void LogChecked(string updates);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check {Family} for updates")]
    private partial void LogFailed(Exception exception, string family);

    [LoggerMessage(Level = LogLevel.Error, Message = "The daily runner update check stopped")]
    private partial void LogStopped(Exception exception);
}
