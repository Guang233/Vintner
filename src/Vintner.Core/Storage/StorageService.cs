using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Prefixes;
using Vintner.Core.Processes;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Core.Tracking;

namespace Vintner.Core.Storage;

public enum StorageKind
{
    Prefixes,
    Runners,
}

/// <summary>
/// Where prefixes and downloaded runners are kept (FR-GEN-03, docs/modules/03-prefix.md §2.1).
/// Choosing a folder only affects what is created from then on; what exists keeps working where it
/// is until the user has it moved. Linux only.
/// </summary>
public sealed partial class StorageService(
    PrefixService prefixes,
    RunnerService runners,
    LibraryService library,
    GameSessionService sessions,
    ISettingsService settings,
    ITaskQueue tasks,
    IProcessRunner processes,
    ILogger<StorageService> logger)
{
    private const string StagingSuffix = ".vintner-moving";

    public string Root(StorageKind kind) => kind == StorageKind.Prefixes ? prefixes.PrefixRoot : runners.ManagedRoot;

    public bool IsDefault(StorageKind kind) =>
        (kind == StorageKind.Prefixes ? settings.Current.Prefixes.Directory : settings.Current.Runners.Directory) is null;

    /// <summary>
    /// Keeps new prefixes or runners below <paramref name="folder"/> (null for the default place). A
    /// folder with other things in it gets a subfolder of its own.
    /// </summary>
    /// <returns>The directory used.</returns>
    /// <exception cref="RunnerException">The folder cannot hold prefixes or runners.</exception>
    public async Task<string> UseAsync(StorageKind kind, string? folder, CancellationToken cancellationToken = default)
    {
        var target = folder is null ? null : DirectoryFor(kind, Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        if (target is not null)
        {
            if ((await prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false)).Any(p => IsInside(target, p.Path))
                || runners.Runners.Any(r => r.Path.Length > 0 && IsInside(target, r.Path)))
            {
                throw new RunnerException(LocalizableText.Of("Storage.Error.InUse", ("path", target)));
            }

            await ProbeAsync(target, cancellationToken).ConfigureAwait(false);
        }

        var previous = Root(kind);
        await settings.UpdateAsync(
            s => kind == StorageKind.Prefixes
                ? s with { Prefixes = new PrefixSettings { Directory = target, PastDirectories = Past(s.Prefixes.PastDirectories, s.Prefixes.Directory) } }
                : s with { Runners = s.Runners with { Directory = target, PastDirectories = Past(s.Runners.PastDirectories, s.Runners.Directory) } },
            cancellationToken).ConfigureAwait(false);
        var current = Root(kind);
        LogRootChanged(kind, previous, current);
        return current;
    }

    /// <summary>How many prefixes or runners are still in an earlier folder.</summary>
    public async Task<int> CountElsewhereAsync(StorageKind kind, CancellationToken cancellationToken = default) => kind == StorageKind.Prefixes
        ? (await PrefixesElsewhereAsync(cancellationToken).ConfigureAwait(false)).Count
        : RunnersElsewhere().Count;

    /// <summary>Moves everything of this kind into the current folder. Games cannot be started meanwhile.</summary>
    public async Task<BackgroundTask> MoveHereAsync(StorageKind kind, CancellationToken cancellationToken = default)
    {
        var all = await prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.MoveStorage." + kind, ("path", Root(kind))),
            Locks = ["storage", .. all.Select(p => "prefix:" + p.Id)],
            Work = ctx => MoveCoreAsync(kind, ctx),
        });
    }

    private async Task MoveCoreAsync(StorageKind kind, ITaskContext ctx)
    {
        using var hold = prefixes.HoldLaunches();
        var translated = (await library.GetAllAsync(ctx.CancellationToken).ConfigureAwait(false))
            .Where(g => g.Kind == GameKind.Translated).ToDictionary(g => g.Id);
        if (sessions.Active.Select(a => translated.GetValueOrDefault(a.GameId)).FirstOrDefault(g => g is not null) is { } running)
        {
            throw new RunnerException(LocalizableText.Of("Storage.Error.Running", ("game", running.Title)));
        }

        if (kind == StorageKind.Prefixes)
        {
            var items = await PrefixesElsewhereAsync(ctx.CancellationToken).ConfigureAwait(false);
            for (var i = 0; i < items.Count; i++)
            {
                ctx.ReportProgress((double)i / items.Count, LocalizableText.Of("Task.Step.Moving", ("name", items[i].Name)));
                await MovePrefixAsync(items[i], ctx).ConfigureAwait(false);
            }
        }
        else
        {
            var items = RunnersElsewhere();
            try
            {
                for (var i = 0; i < items.Count; i++)
                {
                    ctx.ReportProgress((double)i / items.Count, LocalizableText.Of("Task.Step.Moving", ("name", items[i].DisplayName)));
                    var target = Path.Combine(Root(kind), items[i].Type == RunnerType.Proton ? "proton" : "wine", Path.GetFileName(items[i].Path));
                    if (Directory.Exists(target))
                    {
                        ctx.Log($"{target} exists already; {items[i].Path} stays where it is.");
                        continue;
                    }

                    var source = items[i].Path;
                    if (await PlaceAsync(source, target, ctx).ConfigureAwait(false))
                    {
                        RemoveSource(source, ctx);
                    }

                    LogMoved(items[i].DisplayName, source, target);
                }
            }
            finally
            {
                runners.Refresh();
            }
        }
    }

    private async Task MovePrefixAsync(Prefix prefix, ITaskContext ctx)
    {
        var source = prefix.Path;
        var target = Path.Combine(Root(StorageKind.Prefixes), Path.GetFileName(Path.TrimEndingDirectorySeparator(source)));
        for (var (i, name) = (2, target); Directory.Exists(target); i++)
        {
            target = $"{name}-{i}";
        }

        // A prefix that no game has used yet has no files.
        var exists = Directory.Exists(source);
        var copied = exists && await PlaceAsync(source, target, ctx).ConfigureAwait(false);
        try
        {
            // From here on it is one step: the record, the games in it and the files belong together.
            prefix.Path = target;
            await prefixes.UpdateAsync(prefix, CancellationToken.None).ConfigureAwait(false);
        }
        catch when (exists)
        {
            prefix.Path = source;
            if (copied)
            {
                RunnerService.DeleteTree(target);
            }
            else
            {
                Directory.Move(target, source);
            }

            throw;
        }

        await FollowGamesAsync(source, target, ctx).ConfigureAwait(false);
        if (copied)
        {
            RemoveSource(source, ctx);
        }

        LogMoved(prefix.Name, source, target);
    }

    /// <summary>Games installed inside the prefix point to its new place.</summary>
    private async Task FollowGamesAsync(string source, string target, ITaskContext ctx)
    {
        PathMapping[] mapping = [new(source, target)];
        string Follow(string path) => PathRemap.Apply(path, mapping);
        Launching.LaunchSettings FollowSettings(Launching.LaunchSettings launch) =>
            launch.WorkingDirectory is { } directory ? launch with { WorkingDirectory = Follow(directory) } : launch;
        foreach (var game in await library.GetAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (!IsInside(game.InstallDirectory, source) && !game.LaunchProfiles.Any(p => Path.IsPathRooted(p.Executable) && IsInside(p.Executable, source)))
            {
                continue;
            }

            game.InstallDirectory = Follow(game.InstallDirectory);
            game.Settings = FollowSettings(game.Settings);
            foreach (var profile in game.LaunchProfiles)
            {
                profile.Executable = Path.IsPathRooted(profile.Executable) ? Follow(profile.Executable) : profile.Executable;
                profile.Settings = FollowSettings(profile.Settings);
            }

            await library.UpdateAsync(game, CancellationToken.None).ConfigureAwait(false);
            ctx.Log($"{game.Title}: {game.InstallDirectory}");
        }
    }

    /// <summary>Renames within a file system; copies to another one, leaving the source to the caller.</summary>
    /// <returns>Whether it was copied.</returns>
    private async Task<bool> PlaceAsync(string source, string target, ITaskContext ctx)
    {
        ctx.CancellationToken.ThrowIfCancellationRequested();
        ctx.Log($"{source} → {target}");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            Directory.Move(source, target);
            return false;
        }
        catch (IOException) when (Directory.Exists(source) && !Directory.Exists(target))
        {
            ctx.Log("On another file system: copying.");
        }

        var size = await Task.Run(() => RunnerRemovalService.SizeOf(source), ctx.CancellationToken).ConfigureAwait(false);
        var free = new DriveInfo(Path.GetDirectoryName(target)!).AvailableFreeSpace;
        if (size > free)
        {
            throw new RunnerException(LocalizableText.Of(
                "Storage.Error.NoSpace", ("name", Path.GetFileName(source)), ("size", Gigabytes(size)), ("free", Gigabytes(free))));
        }

        // cp keeps links, permissions and times, which prefixes and runners depend on.
        var staging = target + StagingSuffix;
        RunnerService.DeleteTree(staging);
        try
        {
            var result = await processes.RunAsync(
                new ProcessSpec { Command = ["cp", "-a", "--reflink=auto", "--", source, staging] }, ctx.Log, ctx.CancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new RunnerException(LocalizableText.Of("Storage.Error.CopyFailed", ("path", source)));
            }

            Directory.Move(staging, target);
        }
        catch
        {
            TryDelete(staging);
            throw;
        }

        return true;
    }

    private void RemoveSource(string source, ITaskContext ctx)
    {
        try
        {
            RunnerService.DeleteTree(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The copy is in use already; what is left only takes up space.
            ctx.Log($"Could not remove {source}: {ex.Message}");
            LogSourceLeft(ex, source);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            RunnerService.DeleteTree(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Reported by what failed before.
        }
    }

    private async Task<List<Prefix>> PrefixesElsewhereAsync(CancellationToken cancellationToken) =>
        [.. (await prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => !p.IsExternal && prefixes.IsManaged(p.Path) && !IsInside(p.Path, prefixes.PrefixRoot))];

    private List<Runner> RunnersElsewhere() =>
        [.. runners.Runners.Where(r => r.Origin == RunnerOrigin.Managed && !IsInside(r.Path, runners.ManagedRoot))];

    private string DirectoryFor(StorageKind kind, string folder)
    {
        var known = kind == StorageKind.Prefixes ? prefixes.PrefixRoots : runners.ManagedRoots;
        return known.Contains(folder, StringComparer.Ordinal) || !Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any()
            ? folder
            : Path.Combine(folder, "Vintner", kind == StorageKind.Prefixes ? "prefixes" : "runners");
    }

    /// <summary>Wine needs symbolic links, permissions and programs that may run (not FAT, exFAT or noexec).</summary>
    private async Task ProbeAsync(string directory, CancellationToken cancellationToken)
    {
        var probe = Path.Combine(directory, ".vintner-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(probe);
            var script = Path.Combine(probe, "run");
            await File.WriteAllTextAsync(script, "#!/bin/sh\nexit 0\n", cancellationToken).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var link = Path.Combine(probe, "link");
            File.CreateSymbolicLink(link, "run");
            var result = await processes.RunAsync(new ProcessSpec { Command = [link] }, null, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new RunnerException(LocalizableText.Of("Storage.Error.NotSuitable", ("path", directory)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            LogNotSuitable(ex, directory);
            throw new RunnerException(LocalizableText.Of("Storage.Error.NotSuitable", ("path", directory)), ex);
        }
        finally
        {
            TryDelete(probe);
        }
    }

    private static List<string> Past(IReadOnlyList<string> past, string? current) =>
        current is null ? [.. past] : [.. past.Where(p => p != current), current];

    private static bool IsInside(string path, string directory)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        return full == parent || full.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string Gigabytes(long bytes) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 30):0.0} GB");

    [LoggerMessage(Level = LogLevel.Information, Message = "{Kind} are kept in {To} from now on (was {From})")]
    private partial void LogRootChanged(StorageKind kind, string from, string to);

    [LoggerMessage(Level = LogLevel.Information, Message = "Moved {Name} from {From} to {To}")]
    private partial void LogMoved(string name, string from, string to);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The moved files could not be removed from {Path}")]
    private partial void LogSourceLeft(Exception ex, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Path} cannot hold prefixes or runners")]
    private partial void LogNotSuitable(Exception ex, string path);
}
