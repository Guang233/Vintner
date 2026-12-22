using Microsoft.Extensions.Logging;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Prefixes;
using Vintner.Core.Settings;
using Vintner.Core.Tracking;

namespace Vintner.Core.Runners;

/// <summary>What refers to exactly one runner.</summary>
public sealed record RunnerUsage(IReadOnlyList<Prefix> Prefixes, bool IsDefault)
{
    public bool IsUsed => IsDefault || Prefixes.Count > 0;
}

/// <summary>A superseded download: either a runner or a component.</summary>
public sealed record OldBuild(string Name, string Path, Runner? Runner, InstalledComponent? Component);

/// <summary>
/// Removes runners without leaving games pointing at them, and finds superseded downloads
/// (docs/modules/02-runners.md §5).
/// </summary>
public sealed partial class RunnerRemovalService(
    RunnerService runners,
    PrefixService prefixes,
    LibraryService library,
    ISettingsService settings,
    ILogger<RunnerRemovalService> logger,
    GameSessionService? sessions = null)
{
    private readonly ILogger<RunnerRemovalService> _logger = logger;

    public async Task<RunnerUsage> UsageAsync(Runner runner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        var reference = RunnerRef.Exact(runner.Id);
        var all = await prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return new RunnerUsage(
            [.. all.Where(p => p.ParsedRunnerRef == reference)],
            RunnerRef.Parse(settings.Current.Runners.DefaultRunner) == reference);
    }

    /// <summary>What users of a removed runner get: the newest other build of its family, else the default.</summary>
    public RunnerRef ReplacementFor(Runner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return runners.Runners.Any(r => r.Id != runner.Id && r.Type == runner.Type && r.Family == runner.Family)
            ? RunnerRef.Latest(runner.Family)
            : RunnerRef.Default;
    }

    /// <summary>Deletes a runner and moves everything that named it to <see cref="ReplacementFor"/>.</summary>
    public async Task DeleteAsync(Runner runner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        if (await RunningGameAsync(runner, cancellationToken).ConfigureAwait(false) is { } game)
        {
            throw new RunnerException(LocalizableText.Of("Runner.Error.InUse", ("name", runner.DisplayName), ("game", game)));
        }

        var usage = await UsageAsync(runner, cancellationToken).ConfigureAwait(false);
        var replacement = ReplacementFor(runner);
        await runners.DeleteAsync(runner).ConfigureAwait(false);
        if (usage.IsDefault)
        {
            await runners.SetDefaultAsync(replacement).ConfigureAwait(false);
        }

        foreach (var prefix in usage.Prefixes)
        {
            prefix.RunnerRef = replacement.ToString();
            await prefixes.UpdateAsync(prefix, cancellationToken).ConfigureAwait(false);
            var name = prefix.Name;
            LogReplaced(name, runner.Id, prefix.RunnerRef);
        }
    }

    /// <summary>
    /// Downloads of Vintner's that a newer download of the same source and variant supersedes.
    /// Builds a prefix or the default setting names are left out, and so is everything Vintner
    /// did not download.
    /// </summary>
    public async Task<IReadOnlyList<OldBuild>> FindOldAsync(CancellationToken cancellationToken = default)
    {
        var all = await prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var named = all.Select(p => p.ParsedRunnerRef)
            .Append(RunnerRef.Parse(settings.Current.Runners.DefaultRunner))
            .Where(r => r.Kind == RunnerRefKind.Exact)
            .Select(r => r.Value)
            .ToHashSet(StringComparer.Ordinal);
        var old = runners.Runners
            .Where(r => r.Origin == RunnerOrigin.Managed)
            .GroupBy(r => RunnerDiscovery.ReadMarker(r.Path) is { } marker ? (marker.Source, marker.Variant) : (r.Family, string.Empty))
            .SelectMany(g => g.OrderByDescending(r => r.Version, RunnerVersion.Comparer).Skip(1))
            .Where(r => !named.Contains(r.Id))
            .Select(r => new OldBuild(r.DisplayName, r.Path, r, null));
        var components = runners.Components
            .GroupBy(c => c.Kind)
            .SelectMany(g => g.OrderByDescending(c => c.Version, RunnerVersion.Comparer).Skip(1))
            .Select(c => new OldBuild(c.DisplayName, c.Path, null, c));
        return [.. old, .. components];
    }

    public Task DeleteAsync(OldBuild build, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(build);
        return build.Runner is { } runner ? DeleteAsync(runner, cancellationToken) : runners.DeleteComponentAsync(build.Component!);
    }

    /// <summary>Bytes in a directory, without following symbolic links.</summary>
    public static long SizeOf(string directory) =>
        new DirectoryInfo(directory)
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Sum(f => f.Length);

    private async Task<string?> RunningGameAsync(Runner runner, CancellationToken cancellationToken)
    {
        foreach (var session in sessions?.Active ?? [])
        {
            if (await library.GetAsync(session.GameId, cancellationToken).ConfigureAwait(false) is { PrefixId: { } id } game
                && (await prefixes.GetAsync(id, cancellationToken).ConfigureAwait(false))?.LastRunnerId == runner.Id)
            {
                return game.Title;
            }
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Prefix {Prefix} used the removed runner {Removed}; it now uses {Replacement}")]
    private partial void LogReplaced(string prefix, string removed, string replacement);
}
