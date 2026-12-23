using System.Text;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Processes;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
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
public sealed partial class PrefixService : ILaunchContextProvider, Saves.IPrefixRegistry
{
    private const int MaxRestarts = 3;

    private const string DrivesKey = @"HKLM\Software\Wine\Drives";

    private readonly IPrefixRepository _prefixes;
    private readonly LibraryService _library;
    private readonly RunnerService _runners;
    private readonly ITaskQueue _tasks;
    private readonly IProcessRunner _processes;
    private readonly TimeProvider _time;
    private readonly ILogger<PrefixService> _logger;
    private readonly Fonts.FontService? _fonts;
    private readonly ISettingsService _settings;
    private readonly string _defaultRoot;
    private int _held;

    public PrefixService(
        IPrefixRepository prefixes,
        LibraryService library,
        RunnerService runners,
        ITaskQueue tasks,
        IProcessRunner processes,
        IAppPaths paths,
        ISettingsService settings,
        TimeProvider time,
        ILogger<PrefixService> logger,
        Fonts.FontService? fonts = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _fonts = fonts;
        _prefixes = prefixes;
        _library = library;
        _runners = runners;
        _tasks = tasks;
        _processes = processes;
        _time = time;
        _logger = logger;
        _settings = settings;
        _defaultRoot = Path.Combine(paths.DataDirectory, "prefixes");
    }

    /// <summary>Where new prefixes are created: the user's folder or the default one.</summary>
    public string PrefixRoot => _settings.Current.Prefixes.Directory ?? _defaultRoot;

    /// <summary>Everywhere Vintner has put prefixes, the current folder first.</summary>
    public IReadOnlyList<string> PrefixRoots =>
        [.. new[] { PrefixRoot, _defaultRoot }.Concat(_settings.Current.Prefixes.PastDirectories).Distinct(StringComparer.Ordinal)];

    /// <summary>No game that needs a prefix starts until the result is disposed: prefixes or runners are being moved.</summary>
    public IDisposable HoldLaunches()
    {
        Interlocked.Increment(ref _held);
        return new Hold(this);
    }

    private void ThrowIfHeld()
    {
        if (Volatile.Read(ref _held) > 0)
        {
            throw new LaunchException(LaunchError.StartFailed, LocalizableText.Of("Storage.Error.Moving"));
        }
    }

    private sealed class Hold(PrefixService service) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                Interlocked.Decrement(ref service._held);
            }
        }
    }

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

    /// <summary>A dedicated prefix for a game that is about to be installed (no owner yet).</summary>
    public async Task<Prefix> CreateForInstallAsync(string name, CancellationToken cancellationToken = default)
    {
        var prefix = new Prefix
        {
            Name = name,
            Path = UniquePath(name),
            RunnerType = _runners.DefaultRunner()?.Type ?? RunnerType.Proton,
            CreatedAt = _time.GetUtcNow(),
        };
        await _prefixes.AddAsync(prefix, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return prefix;
    }

    /// <summary>
    /// Registers a prefix created outside Vintner (e.g. a Steam compatdata). Vintner never deletes
    /// its files. An existing record for the same path is reused.
    /// </summary>
    public async Task<Prefix> RegisterExternalAsync(string name, string path, RunnerRef runner, CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(path);
        var existing = (await _prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(p => p.Path == full);
        if (existing is not null)
        {
            return existing;
        }

        var prefix = new Prefix
        {
            Name = name,
            Path = full,
            IsExternal = true,
            RunnerType = Directory.Exists(Path.Combine(full, "pfx")) ? RunnerType.Proton : _runners.DefaultRunner()?.Type ?? RunnerType.Wine,
            RunnerRef = runner.ToString(),
            CreatedAt = _time.GetUtcNow(),
        };
        await _prefixes.AddAsync(prefix, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return prefix;
    }

    /// <summary>Makes <paramref name="game"/> use <paramref name="prefix"/>; an unowned non-shared prefix becomes its dedicated prefix.</summary>
    public async Task AttachAsync(Prefix prefix, Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(game);
        if (!prefix.IsShared && prefix.OwnerGameId is null)
        {
            var stored = await _prefixes.GetAsync(prefix.Id, cancellationToken).ConfigureAwait(false) ?? prefix;
            stored.OwnerGameId = game.Id;
            await _prefixes.UpdateAsync(stored, cancellationToken).ConfigureAwait(false);
        }

        await SetGamePrefixAsync(game.Id, prefix.Id, cancellationToken).ConfigureAwait(false);
        game.PrefixId = prefix.Id;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Creates the prefix (<c>wineboot -u</c>) when it does not exist yet.</summary>
    public async Task EnsureInitializedAsync(Prefix prefix, ITaskContext ctx)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(ctx);
        if (!PrefixLayout.IsInitialized(prefix.Path))
        {
            var stored = await _prefixes.GetAsync(prefix.Id, ctx.CancellationToken).ConfigureAwait(false) ?? prefix;
            await InitializeAsync(BuildToolContext(stored), ctx).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs an installer (exe or msi) in the prefix with the prefix's locale; Wine's menu
    /// integration is disabled so no host menu entries are created. Waits for every process.
    /// </summary>
    public async Task<int?> RunInstallerAsync(Prefix prefix, string installer, ITaskContext ctx)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(ctx);
        var stored = await _prefixes.GetAsync(prefix.Id, ctx.CancellationToken).ConfigureAwait(false) ?? prefix;
        var context = BuildToolContext(stored);
        if (!PrefixLayout.IsInitialized(stored.Path))
        {
            await InitializeAsync(context, ctx).ConfigureAwait(false);
        }

        var (command, env) = Path.GetExtension(installer).Equals(".msi", StringComparison.OrdinalIgnoreCase)
            ? RunnerCommand.Run(context, "msiexec", ["/i", installer])
            : RunnerCommand.Run(context, installer, []);
        env["WINEDLLOVERRIDES"] = "winemenubuilder.exe=d";
        if (stored.Settings.Locale is { } locale)
        {
            env["LANG"] = locale;
            env["LC_ALL"] = locale;
        }

        ctx.Log("$ " + ShellWords.Join(command));
        var result = await _processes.RunAsync(
            new ProcessSpec { Command = command, EnvironmentSet = env, WorkingDirectory = Path.GetDirectoryName(installer) },
            ctx.Log,
            ctx.CancellationToken).ConfigureAwait(false);
        await WaitForWineServerAsync(context, ctx.CancellationToken).ConfigureAwait(false);
        await RestartIfPendingAsync(context, env, ctx).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return result.ExitCode;
    }

    /// <summary>
    /// Restarts Windows (<c>wineboot -r</c>) while an installer left work for the next start, so a
    /// setup in two parts finishes now rather than when the game is first launched. A failure is
    /// only logged: Wine does the same work at its next start.
    /// </summary>
    private async Task RestartIfPendingAsync(RunnerLaunchContext context, IReadOnlyDictionary<string, string> environment, ITaskContext ctx)
    {
        // The second part may ask for another restart; an entry that keeps coming back must not loop forever.
        for (var i = 0; i < MaxRestarts && PrefixLayout.WinePrefix(context.Prefix.Path) is { } winePrefix; i++)
        {
            var pending = PendingRestart.Find(winePrefix);
            if (pending.Count == 0)
            {
                return;
            }

            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Restarting"));
            foreach (var item in pending)
            {
                ctx.Log($"Waiting for a restart: {item}");
            }

            var (command, env) = RunnerCommand.Run(context, "wineboot", ["-r"]);
            foreach (var (name, value) in environment)
            {
                env.TryAdd(name, value);
            }

            ctx.Log("$ " + ShellWords.Join(command));
            var result = await _processes.RunAsync(new ProcessSpec { Command = command, EnvironmentSet = env }, ctx.Log, ctx.CancellationToken).ConfigureAwait(false);
            await WaitForWineServerAsync(context, ctx.CancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                ctx.Log($"wineboot -r failed with code {result.ExitCode}; the work is done at the next start instead.");
                return;
            }
        }
    }

    /// <summary>
    /// Shows a folder as a CD drive: a drive link, the volume label Wine reads from
    /// <c>.windows-label</c>, and the drive type (docs/modules/04-installation.md §5).
    /// </summary>
    /// <returns>The drive, such as <c>d:</c>.</returns>
    public async Task<string?> InsertDiscAsync(Prefix prefix, string folder, string label, ITaskContext ctx)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(ctx);
        if (PrefixLayout.WinePrefix(prefix.Path) is not { } winePrefix)
        {
            return null;
        }

        var devices = Path.Combine(winePrefix, "dosdevices");
        var taken = Directory.EnumerateFileSystemEntries(devices).Select(e => char.ToLowerInvariant(Path.GetFileName(e)[0]) + (Path.GetFileName(e).Contains(':', StringComparison.Ordinal) ? ":" : string.Empty)).ToHashSet();
        var drive = Enumerable.Range('d', 'y' - 'd' + 1).Select(c => (char)c + ":").FirstOrDefault(d => !taken.Contains(d));
        if (drive is null)
        {
            return null;
        }

        await File.WriteAllTextAsync(Path.Combine(folder, ".windows-label"), label + "\n", ctx.CancellationToken).ConfigureAwait(false);
        await SetDriveTypeAsync(prefix, ["add", DrivesKey, "/v", drive, "/d", "cdrom", "/f"], ctx).ConfigureAwait(false);
        Directory.CreateSymbolicLink(Path.Combine(devices, drive), folder);
        ctx.Log($"Drive {drive} is the disc ({folder}).");
        return drive;
    }

    /// <summary>Removes the drive again.</summary>
    public async Task EjectDiscAsync(Prefix prefix, string drive, ITaskContext ctx)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(ctx);
        if (PrefixLayout.WinePrefix(prefix.Path) is not { } winePrefix)
        {
            return;
        }

        var link = new FileInfo(Path.Combine(winePrefix, "dosdevices", drive));
        if (link.LinkTarget is not null)
        {
            link.Delete();
        }

        // After "installation finished" the installer may still run, and Proton would wait for it.
        // The leftover type has no effect without the link.
        if (!ctx.CancellationToken.IsCancellationRequested)
        {
            await SetDriveTypeAsync(prefix, ["delete", DrivesKey, "/v", drive, "/f"], ctx).ConfigureAwait(false);
        }
    }

    private async Task SetDriveTypeAsync(Prefix prefix, IReadOnlyList<string> arguments, ITaskContext ctx)
    {
        var stored = await _prefixes.GetAsync(prefix.Id, ctx.CancellationToken).ConfigureAwait(false) ?? prefix;
        var context = BuildToolContext(stored);
        var (command, env) = RunnerCommand.Run(context, "reg", arguments);
        var result = await _processes.RunAsync(new ProcessSpec { Command = command, EnvironmentSet = env }, ctx.Log, ctx.CancellationToken).ConfigureAwait(false);
        await WaitForWineServerAsync(context, ctx.CancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            ctx.Log($"The drive type could not be changed (code {result.ExitCode}).");
        }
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

    /// <summary>Whether using this runner needs another prefix: Proton and Wine prefixes are not interchangeable.</summary>
    public bool NeedsOtherPrefix(Prefix prefix, RunnerRef reference)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return PrefixLayout.IsInitialized(prefix.Path)
               && _runners.Resolve(reference, prefix.RunnerType) is { } runner && runner.Type != prefix.RunnerType;
    }

    /// <summary>The game's own prefix of this type, kept from before it was moved to another one.</summary>
    public async Task<Prefix?> FindDedicatedAsync(Guid gameId, RunnerType type, CancellationToken cancellationToken = default) =>
        (await _prefixes.GetAllAsync(cancellationToken).ConfigureAwait(false))
        .FirstOrDefault(p => p.OwnerGameId == gameId && !p.IsShared && p.RunnerType == type && PrefixLayout.IsInitialized(p.Path));

    /// <summary>
    /// Moves a game to a prefix of the runner's type (docs/modules/03-prefix.md §3.2): its own from
    /// earlier, or a new one with the same settings and <paramref name="template"/>. Files in the
    /// Windows user folders come along, except from a shared prefix. The previous prefix is kept, and
    /// the game only changes over once everything worked.
    /// </summary>
    public BackgroundTask MoveToRunner(Game game, Prefix from, RunnerRef reference, PrefixTemplate? template = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(from);
        var runner = _runners.Resolve(reference)
                     ?? throw new RunnerException(LocalizableText.Of("Launch.Error.RunnerNotFound", ("runner", reference.ToString())));
        return _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.MovePrefix", ("game", game.Title), ("runner", runner.DisplayName)),
            Locks = ["prefix:" + from.Id],
            Work = ctx => MoveToRunnerCoreAsync(game, from, reference, runner.Type, template, ctx),
        });
    }

    private async Task MoveToRunnerCoreAsync(
        Game game, Prefix from, RunnerRef reference, RunnerType type, PrefixTemplate? template, ITaskContext ctx)
    {
        var existing = await FindDedicatedAsync(game.Id, type, ctx.CancellationToken).ConfigureAwait(false);
        var name = $"{game.Title} ({type})";
        var target = existing ?? new Prefix
        {
            Name = name,
            OwnerGameId = game.Id,
            Path = UniquePath(name),
            RunnerType = type,
            CreatedAt = _time.GetUtcNow(),
        };
        target.RunnerRef = reference.ToString();
        if (existing is null)
        {
            await _prefixes.AddAsync(target, ctx.CancellationToken).ConfigureAwait(false);
        }

        try
        {
            if (existing is null)
            {
                await InitializeAsync(BuildToolContext(target), ctx).ConfigureAwait(false);
                if (!PrefixLayout.IsInitialized(target.Path))
                {
                    throw new RunnerException(LocalizableText.Of("Prefix.Error.NotInitialized"));
                }

                if (template is not null)
                {
                    await ApplyTemplateCoreAsync(target.Id, template, ctx).ConfigureAwait(false);
                    target = await _prefixes.GetAsync(target.Id, ctx.CancellationToken).ConfigureAwait(false) ?? target;
                }

                // The user may have changed the settings since the template was applied.
                target.Settings = from.Settings;
            }

            if (from.IsShared)
            {
                ctx.Log("Files of the shared prefix are not copied: they may belong to other games.");
            }
            else
            {
                ctx.ReportProgress(null, LocalizableText.Of("Task.Step.CopyingFiles"));
                var result = PrefixUserFiles.Copy(from.Path, target.Path, _time.GetUtcNow(), ctx.Log, ctx.CancellationToken);
                ctx.Log($"User files: {result.Copied} copied, {result.Replaced} replaced by newer ones, {result.Kept} left as they were.");
            }

            await _prefixes.UpdateAsync(target, ctx.CancellationToken).ConfigureAwait(false);
            await SetGamePrefixAsync(game.Id, target.Id, ctx.CancellationToken).ConfigureAwait(false);
        }
        catch when (existing is null)
        {
            // The game still uses the previous prefix; the unfinished one is of no use.
            await DeleteAsync(target, deleteFiles: true, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        LogMoved(game.Title, from.Path, target.Path);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Changes the runner; switching between Proton and Wine is refused once the prefix exists.</summary>
    public async Task SetRunnerAsync(Prefix prefix, RunnerRef reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        // "Default" means the default of the prefix's type once the prefix exists.
        var resolved = _runners.Resolve(reference, PrefixLayout.IsInitialized(prefix.Path) ? prefix.RunnerType : null);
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
        if (deleteFiles && !prefix.IsExternal && IsManaged(prefix.Path))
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

    /// <inheritdoc />
    public async Task PrepareAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Kind != GameKind.Translated)
        {
            return;
        }

        ThrowIfHeld();
        var context = BuildContext(await EnsureForGameAsync(game, cancellationToken).ConfigureAwait(false));
        if (PrefixLayout.IsInitialized(context.Prefix.Path) || WineAddons.Overrides(context.Runner) is null)
        {
            return;
        }

        Directory.CreateDirectory(context.Prefix.Path);
        var (command, env) = CreateCommand(context);
        var result = await _processes.RunAsync(new ProcessSpec { Command = command, EnvironmentSet = env }, null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            // Wine creates it again when the game starts.
            LogCreateFailed(game.Title, context.Prefix.Path, result.ExitCode, result.Output);
        }

        await WaitForWineServerAsync(context, cancellationToken).ConfigureAwait(false);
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
        var winePrefix = PrefixLayout.WinePrefix(prefix.Path);
        // A self-updating "Proton-GE Latest" says which build it holds.
        var build = runner.Version.Length > 0 && runner.Version != runner.DisplayName ? $" [{runner.Version}]" : string.Empty;
        var notes = new List<string>
        {
            $"Runner:    {runner.DisplayName}{build} ({runner.Id}) at {runner.Path}",
            $"Prefix:    {prefix.Path}{(!initialized ? " (will be created)" : winePrefix is not null && ComponentLayout.Is64Bit(winePrefix) ? " (64-bit)" : " (32-bit)")}",
        };
        if (prefix.Components.Count > 0)
        {
            notes.Add($"Components: {string.Join(", ", prefix.Components.Select(c => $"{ComponentLayout.Name(c.Kind)} {c.Version}"))}");
        }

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
                await InstallVerbsCoreAsync(BuildToolContext(prefix), verbs, ctx).ConfigureAwait(false);
                Changed?.Invoke(this, EventArgs.Empty);
            },
        });
    }

    /// <summary>
    /// Applies a template (docs/modules/03-prefix.md §4): creates the prefix if needed, sets the
    /// locale, installs fonts and replacements, then winetricks verbs.
    /// </summary>
    public BackgroundTask ApplyTemplate(Prefix prefix, PrefixTemplate template)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(template);
        return _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.ApplyTemplate", ("template", TemplateName(template)), ("prefix", prefix.Name)),
            Locks = ["prefix:" + prefix.Id],
            Work = ctx => ApplyTemplateCoreAsync(prefix.Id, template, ctx),
        });
    }

    /// <summary>A built-in template's name is translated; the user's own carry theirs.</summary>
    public static object TemplateName(PrefixTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.IsBuiltIn || template.Name is null ? LocalizableText.Of("Template." + template.Id) : template.Name;
    }

    private async Task ApplyTemplateCoreAsync(Guid prefixId, PrefixTemplate template, ITaskContext ctx)
    {
        var prefix = await _prefixes.GetAsync(prefixId, ctx.CancellationToken).ConfigureAwait(false)
                     ?? throw new RunnerException(LocalizableText.Of("Prefix.Error.NotFound"));
        var context = BuildToolContext(prefix);
        if (!PrefixLayout.IsInitialized(prefix.Path))
        {
            await InitializeAsync(context, ctx).ConfigureAwait(false);
        }

        if (template.Fonts != FontReplacementSet.None)
        {
            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Fonts"));
            var choices = _fonts is null ? new Fonts.FontChoices(null, null, null) : await _fonts.GetChoicesAsync(ctx.CancellationToken).ConfigureAwait(false);
            var files = FontReplacements.Files(template.Fonts, choices);
            if (files.Count == 0)
            {
                ctx.Log("No CJK fonts found: import fonts in Settings → Fonts. Font replacement skipped.");
            }
            else
            {
                await InstallFontsAsync(context, prefix, files, FontReplacements.Build(template.Fonts, choices), ctx).ConfigureAwait(false);
            }
        }

        if (template.Verbs.Count > 0)
        {
            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Verbs"));
            await InstallVerbsCoreAsync(context, template.Verbs, ctx).ConfigureAwait(false);
        }

        prefix.TemplateId = template.Id;
        if (template.Locale is { } locale)
        {
            prefix.Settings = prefix.Settings with { Locale = locale };
        }

        if (template.Environment is { Count: > 0 } variables)
        {
            // The template's values win; variables it does not mention stay as they were.
            var environment = new Dictionary<string, string?>(prefix.Settings.Environment ?? [], StringComparer.Ordinal);
            foreach (var (name, value) in variables)
            {
                environment[name] = value;
            }

            prefix.Settings = prefix.Settings with { Environment = environment };
            ctx.Log($"Environment: {string.Join(", ", variables.Select(v => $"{v.Key}={v.Value}"))}");
        }

        await _prefixes.UpdateAsync(prefix, ctx.CancellationToken).ConfigureAwait(false);
        LogTemplateApplied(template.Id, template.Name ?? template.Id, prefix.Path);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Copies fonts into <c>windows/Fonts</c>, registers them and writes the replacements.</summary>
    private async Task InstallFontsAsync(
        RunnerLaunchContext context, Prefix prefix, IReadOnlyList<Fonts.FontChoice> files, IReadOnlyDictionary<string, string> replacements, ITaskContext ctx)
    {
        var driveC = PrefixLayout.DriveC(prefix.Path) ?? throw new RunnerException(LocalizableText.Of("Prefix.Error.NotInitialized"));
        var fontsDirectory = Path.Combine(driveC, "windows", "Fonts");
        Directory.CreateDirectory(fontsDirectory);
        var registered = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var font in files)
        {
            var name = Path.GetFileName(font.Path);
            var target = Path.Combine(fontsDirectory, name);
            if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(font.Path).Length)
            {
                ctx.Log($"Copying {font.Path}");
                await using var source = File.OpenRead(font.Path);
                await using var destination = File.Create(target);
                await source.CopyToAsync(destination, ctx.CancellationToken).ConfigureAwait(false);
            }

            registered[$"{font.Family} (TrueType)"] = name;
            if (!prefix.InstalledFonts.Contains(name, StringComparer.Ordinal))
            {
                prefix.InstalledFonts.Add(name);
            }
        }

        // Replacements from a previous template that no longer apply are removed.
        var replacementValues = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var old in prefix.FontReplacements.Keys.Where(k => !replacements.ContainsKey(k)))
        {
            replacementValues[old] = null;
        }

        foreach (var (name, family) in replacements)
        {
            replacementValues[name] = family;
        }

        var vintnerDirectory = Path.Combine(driveC, "vintner");
        Directory.CreateDirectory(vintnerDirectory);
        RegFile.Write(Path.Combine(vintnerDirectory, "fonts.reg"), RegFile.Build([(RegFile.FontsKey, registered), (RegFile.ReplacementsKey, replacementValues)]));
        var (command, env) = RunnerCommand.Run(context, "regedit", ["/S", @"C:\vintner\fonts.reg"]);
        await RunCheckedAsync(command, env, ctx).ConfigureAwait(false);
        prefix.FontReplacements = replacements.ToDictionary(StringComparer.Ordinal);
    }

    private async Task InstallVerbsCoreAsync(RunnerLaunchContext context, IReadOnlyList<string> verbs, ITaskContext ctx)
    {
        var winetricks = _runners.Winetricks().Path;
        if (!context.UsesUmu && winetricks is null)
        {
            throw new RunnerException(LocalizableText.Of("Prefix.Error.WinetricksMissing"));
        }

        if (!context.UsesUmu && !PrefixLayout.IsInitialized(context.Prefix.Path))
        {
            await InitializeAsync(context, ctx).ConfigureAwait(false);
        }

        var (command, env) = RunnerCommand.Winetricks(context, winetricks, verbs);
        await RunCheckedAsync(command, env, ctx, downloads: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Installs, switches or (with a null <paramref name="component"/>) removes a graphics component
    /// in a Wine prefix (docs/modules/02-runners.md §8).
    /// </summary>
    public BackgroundTask SetComponent(Prefix prefix, ComponentKind kind, InstalledComponent? component)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var name = component?.DisplayName ?? ComponentLayout.Name(kind);
        return _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = component is null
                ? LocalizableText.Of("Task.RemoveComponent", ("component", name), ("prefix", prefix.Name))
                : LocalizableText.Of("Task.InstallComponent", ("component", name), ("prefix", prefix.Name)),
            Locks = ["prefix:" + prefix.Id],
            Work = ctx => SetComponentCoreAsync(prefix.Id, kind, component, ctx),
        });
    }

    private async Task SetComponentCoreAsync(Guid prefixId, ComponentKind kind, InstalledComponent? component, ITaskContext ctx)
    {
        var prefix = await _prefixes.GetAsync(prefixId, ctx.CancellationToken).ConfigureAwait(false)
                     ?? throw new RunnerException(LocalizableText.Of("Prefix.Error.NotFound"));
        var context = BuildToolContext(prefix);
        if (context.Runner.Type != RunnerType.Wine)
        {
            throw new RunnerException(LocalizableText.Of("Prefix.Error.ComponentsWineOnly"));
        }

        if (!PrefixLayout.IsInitialized(prefix.Path))
        {
            await InitializeAsync(context, ctx).ConfigureAwait(false);
        }

        var winePrefix = PrefixLayout.WinePrefix(prefix.Path) ?? throw new RunnerException(LocalizableText.Of("Prefix.Error.NotInitialized"));
        var previous = prefix.Components.FirstOrDefault(c => c.Kind == kind);
        IReadOnlyList<ComponentFile> files = [];
        if (component is not null)
        {
            files = ComponentLayout.Plan(component.Path, ComponentLayout.Is64Bit(winePrefix));
            if (files.Count == 0)
            {
                throw new RunnerException(LocalizableText.Of("Runner.Error.InvalidArchive", ("file", component.Path)));
            }

            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.CopyingFiles"));
            foreach (var file in files)
            {
                var target = Path.Combine(winePrefix, file.Target.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                ctx.Log($"{file.Source} → {target}");
                File.Copy(file.Source, target, overwrite: true);
            }
        }

        // Files and overrides of the previous version that the new one does not replace.
        var targets = files.Select(f => f.Target).ToHashSet(StringComparer.Ordinal);
        var stale = (previous?.Files ?? []).Where(f => !targets.Contains(f)).ToList();
        foreach (var file in stale)
        {
            var path = Path.Combine(winePrefix, file.Replace('/', Path.DirectorySeparatorChar));
            ctx.Log($"Removing {path}");
            File.Delete(path);
        }

        var overrides = ComponentLayout.Overrides(files);
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var old in previous?.Overrides ?? [])
        {
            values[old] = null;
        }

        foreach (var dll in overrides)
        {
            values[dll] = "native";
        }

        if (values.Count > 0)
        {
            var vintnerDirectory = Path.Combine(winePrefix, "drive_c", "vintner");
            Directory.CreateDirectory(vintnerDirectory);
            RegFile.Write(Path.Combine(vintnerDirectory, "components.reg"), RegFile.Build([(ComponentLayout.DllOverridesKey, values)]));
            var (command, env) = RunnerCommand.Run(context, "regedit", ["/S", @"C:\vintner\components.reg"]);
            await RunCheckedAsync(command, env, ctx).ConfigureAwait(false);
        }

        // Wine puts its own DLLs back where files were removed.
        if (stale.Count > 0)
        {
            var (command, env) = RunnerCommand.Run(context, "wineboot", ["-u"]);
            await RunCheckedAsync(command, env, ctx).ConfigureAwait(false);
        }

        await WaitForWineServerAsync(context, ctx.CancellationToken).ConfigureAwait(false);

        prefix.Components = [.. prefix.Components.Where(c => c.Kind != kind)];
        if (component is not null)
        {
            prefix.Components.Add(new PrefixComponent
            {
                Kind = kind,
                Version = component.Version,
                Files = [.. files.Select(f => f.Target)],
                Overrides = overrides,
            });
        }

        prefix.Components = [.. prefix.Components.OrderBy(c => c.Kind)];
        await _prefixes.UpdateAsync(prefix, ctx.CancellationToken).ConfigureAwait(false);
        var componentName = ComponentLayout.Name(kind);
        var version = component?.Version ?? "none";
        LogComponentChanged(componentName, version, prefix.Path);
        Changed?.Invoke(this, EventArgs.Empty);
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
            ThrowIfHeld();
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
        var (command, env) = CreateCommand(context);
        await RunCheckedAsync(command, env, ctx).ConfigureAwait(false);
        await WaitForWineServerAsync(context, ctx.CancellationToken).ConfigureAwait(false);
    }

    /// <summary><c>wineboot -u</c>, without Wine's question whether to download Mono or Gecko.</summary>
    private static (List<string> Command, Dictionary<string, string> Environment) CreateCommand(RunnerLaunchContext context)
    {
        var (command, env) = RunnerCommand.Run(context, "wineboot", ["-u"]);
        if (WineAddons.Overrides(context.Runner) is { } overrides)
        {
            env[GameDlls.Variable] = overrides;
        }

        return (command, env);
    }

    /// <summary><c>wineserver -w</c>: waits until the prefix is idle and its registry is written.</summary>
    private async Task WaitForWineServerAsync(RunnerLaunchContext context, CancellationToken cancellationToken)
    {
        if (context.Runner.WineServer is { } server && File.Exists(server))
        {
            await _processes.RunAsync(
                new ProcessSpec { Command = [server, "-w"], EnvironmentSet = new Dictionary<string, string> { ["WINEPREFIX"] = RunnerCommand.RealPrefix(context) } },
                null,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Longer only when something else runs in the prefix.</summary>
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(15);

    public async Task FlushAsync(Prefix prefix, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(FlushTimeout);
        try
        {
            await WaitForWineServerAsync(BuildToolContext(prefix), timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Another program keeps the prefix busy; Wine also writes from time to time.
        }
        catch (Exception ex) when (ex is RunnerException or System.ComponentModel.Win32Exception)
        {
            // Without its runner nothing runs in the prefix either.
        }
    }

    public async Task ImportAsync(Prefix prefix, string file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var context = BuildToolContext(prefix);
        var directory = Path.Combine(PrefixLayout.DriveC(prefix.Path) ?? throw new RunnerException(LocalizableText.Of("Saves.Error.NoPrefix")), "vintner");
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, "saves.reg");
        File.Copy(file, target, overwrite: true);
        try
        {
            var (command, env) = RunnerCommand.Run(context, "regedit", ["/S", @"C:\vintner\saves.reg"]);
            var result = await _processes.RunAsync(new ProcessSpec { Command = command, EnvironmentSet = env }, null, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new RunnerException(LocalizableText.Of("Prefix.Error.CommandFailed", ("code", result.ExitCode)));
            }
        }
        finally
        {
            File.Delete(target);
        }

        await FlushAsync(prefix, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunCheckedAsync(IReadOnlyList<string> command, IReadOnlyDictionary<string, string> env, ITaskContext ctx, string? workingDirectory = null, bool downloads = false)
    {
        ctx.Log("$ " + ShellWords.Join(command));
        foreach (var (name, value) in env.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            ctx.Log($"  {name}={value}");
        }

        var spec = new ProcessSpec { Command = command, EnvironmentSet = env, WorkingDirectory = workingDirectory };
        var result = await _processes.RunAsync(
            downloads ? Net.NetworkProxy.Apply(spec, _settings.Current.Network) : spec,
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

    /// <summary>Whether a path is in one of Vintner's own prefix folders.</summary>
    internal bool IsManaged(string path)
    {
        var full = Path.GetFullPath(path);
        return PrefixRoots.Any(root => full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created prefix for game {GameId} at {Path}")]
    private partial void LogCreated(Guid gameId, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Moved {Game} from prefix {From} to {To}")]
    private partial void LogMoved(string game, string from, string to);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Creating the prefix of {Game} at {Path} failed with code {ExitCode}: {Output}")]
    private partial void LogCreateFailed(string game, string path, int exitCode, string output);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted prefix {Path} (files: {DeleteFiles})")]
    private partial void LogDeleted(string path, bool deleteFiles);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied template {Template} (\"{Name}\") to {Path}")]
    private partial void LogTemplateApplied(string template, string name, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Set {Component} to {Version} in {Path}")]
    private partial void LogComponentChanged(string component, string version, string path);
}
