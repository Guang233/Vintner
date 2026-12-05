using System.Text;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Processes;
using Vintner.Core.Runners;
using Vintner.Core.Tasks;

namespace Vintner.Core.Prefixes;

/// <summary>A program that can be opened inside a prefix (docs/modules/03-prefix.md §9).</summary>
public enum PrefixTool
{
    WineConfig,
    Registry,
    TaskManager,
    ControlPanel,
    Uninstaller,
}

/// <summary>
/// Prefix lifecycle, runner resolution for launches, prefix tools and winetricks
/// (docs/modules/03-prefix.md). Linux only.
/// </summary>
public sealed partial class PrefixService : ILaunchContextProvider
{
    private readonly IPrefixRepository _prefixes;
    private readonly LibraryService _library;
    private readonly RunnerService _runners;
    private readonly ITaskQueue _tasks;
    private readonly IProcessRunner _processes;
    private readonly TimeProvider _time;
    private readonly ILogger<PrefixService> _logger;

    public PrefixService(
        IPrefixRepository prefixes,
        LibraryService library,
        RunnerService runners,
        ITaskQueue tasks,
        IProcessRunner processes,
        IAppPaths paths,
        TimeProvider time,
        ILogger<PrefixService> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _prefixes = prefixes;
        _library = library;
        _runners = runners;
        _tasks = tasks;
        _processes = processes;
        _time = time;
        _logger = logger;
        PrefixRoot = Path.Combine(paths.DataDirectory, "prefixes");
    }

    /// <summary>Default location of new prefixes.</summary>
    public string PrefixRoot { get; }

    /// <summary>Raised after a prefix was added, changed or removed.</summary>
    public event EventHandler? Changed;

    public Task<IReadOnlyList<Prefix>> GetAllAsync(CancellationToken cancellationToken = default) =>
        _prefixes.GetAllAsync(cancellationToken);

    public Task<Prefix?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _prefixes.GetAsync(id, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, int>> CountGamesAsync(CancellationToken cancellationToken = default) =>
        _prefixes.CountGamesAsync(cancellationToken);

    /// <summary>Returns the game's prefix, creating a dedicated one when it has none.</summary>
    public async Task<Prefix> EnsureForGameAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.PrefixId is { } id && await _prefixes.GetAsync(id, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        // A dedicated prefix from before the game was switched to a shared one.
        var owned = (await _prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.OwnerGameId == game.Id);
        if (owned is not null)
        {
            await SetGamePrefixAsync(game.Id, owned.Id, cancellationToken).ConfigureAwait(false);
            game.PrefixId = owned.Id;
            return owned;
        }

        var prefix = new Prefix
        {
            Name = game.Title,
            OwnerGameId = game.Id,
            Path = UniquePath(game.Title),
            RunnerType = _runners.DefaultRunner()?.Type ?? RunnerType.Proton,
            CreatedAt = _time.GetUtcNow(),
        };
        await _prefixes.AddAsync(prefix, cancellationToken).ConfigureAwait(false);
        await SetGamePrefixAsync(game.Id, prefix.Id, cancellationToken).ConfigureAwait(false);
        game.PrefixId = prefix.Id;
        var path = prefix.Path;
        LogCreated(game.Id, path);
        Changed?.Invoke(this, EventArgs.Empty);
        return prefix;
    }

    public async Task<Prefix> CreateSharedAsync(string name, RunnerRef runner, CancellationToken cancellationToken = default)
    {
        var resolved = _runners.Resolve(runner);
        var prefix = new Prefix
        {
            Name = name.Trim(),
            Path = UniquePath(name),
            IsShared = true,
            RunnerRef = runner.ToString(),
            RunnerType = resolved?.Type ?? RunnerType.Proton,
            CreatedAt = _time.GetUtcNow(),
        };
        await _prefixes.AddAsync(prefix, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return prefix;
    }

    /// <summary>
    /// Points a game at a shared prefix, or (null) back at a dedicated one. The previous
    /// dedicated prefix record is kept so switching back does not lose its files.
    /// </summary>
    public async Task AssignAsync(Game game, Guid? sharedPrefixId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (sharedPrefixId is { } shared)
        {
            await SetGamePrefixAsync(game.Id, shared, cancellationToken).ConfigureAwait(false);
            game.PrefixId = shared;
        }
        else
        {
            game.PrefixId = null;
            await EnsureForGameAsync(game, cancellationToken).ConfigureAwait(false);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Changes the runner; switching between Proton and Wine is refused once the prefix exists.</summary>
    public async Task SetRunnerAsync(Prefix prefix, RunnerRef reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var resolved = _runners.Resolve(reference);
        if (resolved is not null && resolved.Type != prefix.RunnerType)
        {
            if (PrefixLayout.IsInitialized(prefix.Path))
            {
                throw new RunnerException(LocalizableText.Of("Prefix.Error.TypeMismatch", ("type", prefix.RunnerType.ToString())));
            }

            prefix.RunnerType = resolved.Type;
        }

        prefix.RunnerRef = reference.ToString();
        await _prefixes.UpdateAsync(prefix, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task UpdateAsync(Prefix prefix, CancellationToken cancellationToken = default)
    {
        await _prefixes.UpdateAsync(prefix, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Deletes a prefix record and optionally its files. Shared prefixes in use are refused.</summary>
    public async Task DeleteAsync(Prefix prefix, bool deleteFiles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var counts = await _prefixes.CountGamesAsync(cancellationToken).ConfigureAwait(false);
        if (prefix.IsShared && counts.GetValueOrDefault(prefix.Id) > 0)
        {
            throw new RunnerException(LocalizableText.Of("Prefix.Error.InUse", ("name", prefix.Name)));
        }

        await _prefixes.DeleteAsync(prefix.Id, cancellationToken).ConfigureAwait(false);
        if (deleteFiles && !prefix.IsExternal && IsUnderRoot(prefix.Path))
        {
            await Task.Run(() => RunnerService.DeleteTree(prefix.Path), cancellationToken).ConfigureAwait(false);
        }

        var path = prefix.Path;
        LogDeleted(path, deleteFiles);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Deletes the dedicated prefix of a game that is being removed.</summary>
    public async Task DeleteDedicatedAsync(Game game, bool deleteFiles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var owned = (await _prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => p.OwnerGameId == game.Id && !p.IsShared)
            .ToList();
        foreach (var prefix in owned)
        {
            await DeleteAsync(prefix, deleteFiles, cancellationToken).ConfigureAwait(false);
        }
    }

    public string? FindProgram(string name) => _runners.FindProgram(name);

    /// <inheritdoc />
    public async Task<RunnerLaunchContext?> GetContextAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Kind != GameKind.Translated)
        {
            return null;
        }

        var prefix = await EnsureForGameAsync(game, cancellationToken).ConfigureAwait(false);
        var context = BuildContext(prefix);

        if (context.Runner.Id != prefix.LastRunnerId)
        {
            prefix.LastRunnerId = context.Runner.Id;
            await _prefixes.UpdateAsync(prefix, cancellationToken).ConfigureAwait(false);
        }

        return context;
    }

    /// <exception cref="LaunchException">No runner matches the prefix.</exception>
    public RunnerLaunchContext BuildContext(Prefix prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        if (_runners.Runners.Count == 0)
        {
            _runners.Refresh();
        }

        var initialized = PrefixLayout.IsInitialized(prefix.Path);
        var reference = prefix.ParsedRunnerRef;
        var runner = _runners.Resolve(reference, initialized ? prefix.RunnerType : null);
        if (runner is null)
        {
            throw _runners.Runners.Count == 0
                ? new LaunchException(LaunchError.NoRunnerInstalled, LocalizableText.Of("Launch.Error.NoRunnerInstalled"))
                : new LaunchException(LaunchError.RunnerNotFound, LocalizableText.Of("Launch.Error.RunnerNotFound", ("runner", reference.ToString())));
        }

        if (runner.Type != prefix.RunnerType && initialized)
        {
            throw new LaunchException(
                LaunchError.RunnerTypeMismatch,
                LocalizableText.Of("Prefix.Error.TypeMismatch", ("type", prefix.RunnerType.ToString())));
        }

        prefix.RunnerType = runner.Type;
        var notes = new List<string>
        {
            $"Runner:    {runner.DisplayName} ({runner.Id})",
            $"Prefix:    {prefix.Path}{(initialized ? string.Empty : " (will be created)")}",
        };

        string? umu = null;
        if (runner.Type == RunnerType.Proton)
        {
            umu = _runners.UmuForLaunch();
            notes.Add(umu is null
                ? "Mode:      Proton without umu (no Steam Linux Runtime container)"
                : $"Mode:      umu ({umu})");
        }

        if (prefix.LastRunnerId is { } last && _runners.Find(last) is { } previous
                                             && previous.Family == runner.Family
                                             && RunnerVersion.Compare(previous.Version, runner.Version) > 0)
        {
            notes.Add($"Warning:   runner downgraded from {previous.DisplayName}; the prefix may break.");
        }

        return new RunnerLaunchContext
        {
            Runner = runner,
            Prefix = prefix,
            UmuPath = umu,
            SteamRoot = _runners.SteamRoots.Count > 0 ? _runners.SteamRoots[0] : null,
            Notes = notes,
        };
    }

    /// <summary>Opens a Wine tool in the prefix as a background task (not tracked as play time).</summary>
    public BackgroundTask RunTool(Prefix prefix, PrefixTool tool)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var program = tool switch
        {
            PrefixTool.WineConfig => "winecfg",
            PrefixTool.Registry => "regedit",
            PrefixTool.TaskManager => "taskmgr",
            PrefixTool.ControlPanel => "control",
            PrefixTool.Uninstaller => "uninstaller",
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };
        return RunProgram(prefix, program, [], LocalizableText.Of("Task.PrefixTool", ("tool", program), ("prefix", prefix.Name)));
    }

    /// <summary>Runs any Windows program (patches, translation tools) in the prefix.</summary>
    public BackgroundTask RunExecutable(Prefix prefix, string executable)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return RunProgram(prefix, executable, [], LocalizableText.Of("Task.PrefixTool", ("tool", Path.GetFileName(executable)), ("prefix", prefix.Name)));
    }

    public BackgroundTask InstallVerbs(Prefix prefix, IReadOnlyList<string> verbs)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.Winetricks", ("verbs", string.Join(' ', verbs)), ("prefix", prefix.Name)),
            Locks = ["prefix:" + prefix.Id],
            Work = async ctx =>
            {
                var context = BuildToolContext(prefix);
                var winetricks = _runners.Winetricks().Path;
                if (!context.UsesUmu && winetricks is null)
                {
                    throw new RunnerException(LocalizableText.Of("Prefix.Error.WinetricksMissing"));
                }

                if (!context.UsesUmu && !PrefixLayout.IsInitialized(prefix.Path))
                {
                    await InitializeAsync(context, ctx).ConfigureAwait(false);
                }

                var (command, env) = RunnerCommand.Winetricks(context, winetricks, verbs);
                await RunCheckedAsync(command, env, ctx).ConfigureAwait(false);
                Changed?.Invoke(this, EventArgs.Empty);
            },
        });
    }

    /// <summary>Stops every process of the prefix (<c>wineserver -k</c>).</summary>
    public async Task KillAllAsync(Prefix prefix, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var context = BuildToolContext(prefix);
        if (RunnerCommand.KillAll(context) is { } kill)
        {
            await _processes.RunAsync(new ProcessSpec { Command = kill.Command, EnvironmentSet = kill.Environment }, null, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public static bool IsValidVerb(string verb) =>
        verb.Length is > 0 and < 64 && verb.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '=' or '.');

    private BackgroundTask RunProgram(Prefix prefix, string program, IReadOnlyList<string> arguments, LocalizableText title) =>
        _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = title,
            Work = async ctx =>
            {
                var context = BuildToolContext(prefix);
                var (command, env) = RunnerCommand.Run(context, program, arguments);
                await RunCheckedAsync(command, env, ctx, workingDirectory: File.Exists(program) ? Path.GetDirectoryName(program) : null)
                    .ConfigureAwait(false);
                Changed?.Invoke(this, EventArgs.Empty);
            },
        });

    private RunnerLaunchContext BuildToolContext(Prefix prefix)
    {
        try
        {
            return BuildContext(prefix);
        }
        catch (LaunchException ex)
        {
            throw new RunnerException(ex.UserMessage ?? LocalizableText.Of("Launch.Error.RunnerRequired"), ex);
        }
    }

    private async Task InitializeAsync(RunnerLaunchContext context, ITaskContext ctx)
    {
        ctx.ReportProgress(null, LocalizableText.Of("Task.Step.CreatingPrefix"));
        Directory.CreateDirectory(context.Prefix.Path);
        var (command, env) = RunnerCommand.Run(context, "wineboot", ["-u"]);
        await RunCheckedAsync(command, env, ctx).ConfigureAwait(false);
    }

    private async Task RunCheckedAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string> env, ITaskContext ctx, string? workingDirectory = null)
    {
        ctx.Log("$ " + ShellWords.Join(command));
        foreach (var (name, value) in env.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            ctx.Log($"  {name}={value}");
        }

        var result = await _processes.RunAsync(
            new ProcessSpec { Command = command, EnvironmentSet = env, WorkingDirectory = workingDirectory },
            ctx.Log,
            ctx.CancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new RunnerException(LocalizableText.Of("Prefix.Error.CommandFailed", ("code", result.ExitCode)));
        }
    }

    private async Task SetGamePrefixAsync(Guid gameId, Guid prefixId, CancellationToken cancellationToken)
    {
        var copy = await _library.GetAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (copy is not null && copy.PrefixId != prefixId)
        {
            copy.PrefixId = prefixId;
            await _library.UpdateAsync(copy, cancellationToken).ConfigureAwait(false);
        }
    }

    private string UniquePath(string name)
    {
        var slug = Slug(name);
        var path = Path.Combine(PrefixRoot, slug);
        for (var i = 2; Directory.Exists(path); i++)
        {
            path = Path.Combine(PrefixRoot, $"{slug}-{i}");
        }

        return path;
    }

    /// <summary>A readable directory name; non-ASCII titles are kept (file systems handle UTF-8).</summary>
    internal static string Slug(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in name.Trim())
        {
            sb.Append(invalid.Contains(c) || char.IsControl(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c);
        }

        var slug = sb.ToString().Trim('.', ' ', '_');
        if (slug.Length > 60)
        {
            slug = slug[..60];
        }

        return slug.Length == 0 ? "prefix" : slug;
    }

    private bool IsUnderRoot(string path)
    {
        var root = Path.GetFullPath(PrefixRoot) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.Ordinal);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created prefix for game {GameId} at {Path}")]
    private partial void LogCreated(Guid gameId, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted prefix {Path} (files: {DeleteFiles})")]
    private partial void LogDeleted(string path, bool deleteFiles);
}
