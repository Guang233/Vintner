using Avalonia.Threading;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Library;

/// <summary>
/// Game commands shared by the library grid, list and detail page, plus user-facing
/// notifications when sessions end.
/// </summary>
public sealed partial class GameActions
{
    private readonly LibraryService _library;
    private readonly GameSessionService _sessions;
    private readonly UiShell _shell;
    private readonly PrefixService? _prefixes;
    private readonly Core.Saves.SaveBackupService _saves;
    private readonly UmuSetup? _umu;
    private readonly ISettingsService _settings;
    private readonly CollectionService _collections;
    private readonly Core.Platform.DesktopShortcuts _shortcuts;
    private readonly Core.Platform.IAppPaths _paths;
    private readonly Microsoft.Extensions.Logging.ILogger<GameActions> _logger;

    public GameActions(
        LibraryService library,
        GameSessionService sessions,
        UiShell shell,
        ImageLoader images,
        ISettingsService settings,
        CollectionService collections,
        Core.Platform.DesktopShortcuts shortcuts,
        Core.Platform.IAppPaths paths,
        Core.Saves.SaveBackupService saves,
        PrefixService? prefixes = null,
        UmuSetup? umu = null,
        Microsoft.Extensions.Logging.ILogger<GameActions>? logger = null)
    {
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<GameActions>.Instance;
        _umu = umu;
        _saves = saves;
        _saves.Found += (_, e) => Dispatcher.UIThread.Post(() => shell.Info(
            Format.Text("Saves.Found", ("title", e.Title)),
            Localizer.Instance["Saves.Found.Detail"],
            Localizer.Instance["Saves.Found.Show"],
            () => SavesRequested?.Invoke(this, e.GameId)));
        _saves.Failed += (_, e) => Dispatcher.UIThread.Post(() => shell.Error(
            Format.Text("Saves.AutoFailed", ("title", e.Title)), UiShell.Describe(e.Error)));
        _shortcuts = shortcuts;
        _paths = paths;
        _collections = collections;
        _library = library;
        _sessions = sessions;
        _shell = shell;
        _settings = settings;
        _prefixes = prefixes;
        Images = images;
        _sessions.SessionEnded += (_, e) => Dispatcher.UIThread.Post(() => OnSessionEndedAsync(e).Forget());
    }

    public ImageLoader Images { get; }

    public NsfwMode NsfwMode => _settings.Current.Metadata.Nsfw;

    public bool LocaleEmulatorConfigured => _settings.Current.LocaleEmulator.Path is { } path && File.Exists(path);

    /// <summary>Global play time source for Steam games.</summary>
    public PlaytimeMode PlaytimeMode => _settings.Current.Steam.PlaytimeMode;

    /// <summary>Raised when the user asks to open a game's detail page.</summary>
    public event EventHandler<Guid>? DetailsRequested;

    public void ShowDetails(GameItemViewModel item) => ShowDetails(item.Id);

    /// <summary>Adds the game to manual collections (FR-LIB-07).</summary>
    public void ManageCollections(GameItemViewModel item) =>
        _shell.ShowDialog(dialog => new CollectionMembershipDialogViewModel(dialog, _collections, item.Game));

    /// <summary>A shortcut that launches the game through Vintner (FR-LIB-09).</summary>
    public async Task CreateShortcutAsync(GameItemViewModel item, Core.Platform.ShortcutLocation location)
    {
        try
        {
            var icon = Core.Platform.DesktopShortcuts.UsesDesktopEntries
                ? ShortcutIcons.Render(item, _paths)
                : item.Game.DefaultProfile?.ResolveExecutablePath(item.Game.InstallDirectory);
            var path = await _shortcuts.CreateAsync(item.Game, location, icon);
            _shell.Success(Format.Text("Shortcut.Created", ("path", path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _shell.Error(ex);
        }
    }

    /// <summary>Opens the game's detail page in the library (from any page).</summary>
    public void ShowDetails(Guid gameId) => DetailsRequested?.Invoke(this, gameId);

    public Task LaunchAsync(GameItemViewModel item, Guid? profileId) => LaunchAsync(item.Id, profileId);

    /// <summary>A game's launch is waiting on a preparation task (installing umu and its runtime), or no longer is (null).</summary>
    public event EventHandler<(Guid GameId, BackgroundTask? Task)>? PreparationChanged;

    /// <summary>Opens the game's detail page on its launch logs.</summary>
    public event EventHandler<Guid>? LogsRequested;

    /// <summary>Opens the game's detail page on its save locations.</summary>
    public event EventHandler<Guid>? SavesRequested;

    public void ShowLogs(Guid gameId) => LogsRequested?.Invoke(this, gameId);

    /// <summary>Opens the game's detail page on its runtime (runner, prefix, winetricks).</summary>
    public event EventHandler<Guid>? RuntimeRequested;

    /// <summary>Opens the game's detail page on its launch settings.</summary>
    public event EventHandler<Guid>? LaunchSettingsRequested;

    /// <summary>Opens the runner downloads: nothing that could run the game is installed.</summary>
    public event EventHandler? RunnerDownloadsRequested;

    public void ShowRunnerDownloads() => RunnerDownloadsRequested?.Invoke(this, EventArgs.Empty);

    /// <param name="debug">Debug launch: detailed Wine/DXVK/VKD3D logging in the launch log.</param>
    public async Task LaunchAsync(Guid gameId, Guid? profileId, bool debug = false)
    {
        if (!await PrepareUmuAsync(gameId))
        {
            return; // the user canceled the preparation
        }

        try
        {
            var session = await _sessions.LaunchAsync(gameId, profileId, debug);
            foreach (var warning in session.Warnings)
            {
                _shell.Warning(Localizer.Instance["Launch.Warning.Title"], Localizer.Instance.Format(warning), Localizer.Instance["Launch.ViewLog"], () => ShowLogs(gameId));
            }

            if (debug)
            {
                _shell.Info(Localizer.Instance["Launch.Debug.Started"]);
            }
        }
        catch (LaunchException ex)
        {
            await ReportLaunchErrorAsync(gameId, ex);
        }
    }

    /// <summary>Starts the game through an ASCII-only path from now on, and starts it.</summary>
    public async Task UseAsciiPathAsync(Guid gameId)
    {
        if (await _library.GetAsync(gameId) is not { } game)
        {
            return;
        }

        game.Settings = game.Settings with { AsciiPath = true };
        await _library.UpdateAsync(game);
        await LaunchAsync(gameId, null);
    }

    /// <summary>Asks where the game's folder is now.</summary>
    public async Task RelocateAsync(Guid gameId)
    {
        if (await UiShell.PickFolderAsync("Relocate.Picker") is { } folder)
        {
            await RelocateAsync(gameId, folder);
        }
    }

    /// <summary>Points the game to its moved folder. Without its program there, the user decides.</summary>
    public async Task RelocateAsync(Guid gameId, string folder)
    {
        if (await _library.GetAsync(gameId) is not { } game)
        {
            return;
        }

        if (await Task.Run(() => GameFolder.Find(game, folder)) is { } found)
        {
            await _library.RelocateAsync(gameId, found);
            _shell.Success(Format.Text("Relocate.Done", ("title", game.Title), ("path", found)));
            return;
        }

        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Localizer.Instance["Relocate.NotFound.Title"],
            Format.Text("Relocate.NotFound.Message", ("program", GameFolder.MainProgram(game) ?? game.DefaultProfile?.Executable), ("path", folder)),
            Localizer.Instance["Relocate.NotFound.Confirm"],
            async _ =>
            {
                await _library.RelocateAsync(gameId, folder);
                LaunchSettingsRequested?.Invoke(this, gameId);
            },
            isDanger: false));
    }

    /// <summary>Says why the game did not start, with a button to the place where that can be fixed.</summary>
    private async Task ReportLaunchErrorAsync(Guid gameId, LaunchException ex)
    {
        var isMoved = ex.Error is LaunchError.ExecutableNotFound or LaunchError.WorkingDirectoryNotFound
                      && await _library.GetAsync(gameId) is { InstallDirectory: { Length: > 0 } directory } && !Directory.Exists(directory);
        var title = LocalizableText.Of("Launch.Error.Title");
        var detail = ex.UserMessage ?? LocalizableText.Of("Launch.Error.StartFailed", ("detail", ex.Message));
        (string Label, Action Open)? fix = ex.Error switch
        {
            _ when isMoved => ("Relocate.Action", () => RelocateAsync(gameId).Forget()),
            LaunchError.NoRunnerInstalled => ("Launch.Fix.Download", ShowRunnerDownloads),
            LaunchError.RunnerNotFound or LaunchError.RunnerTypeMismatch => ("Launch.Fix.Runner", () => RuntimeRequested?.Invoke(this, gameId)),
            LaunchError.WrapperNotFound when OperatingSystem.IsLinux() => ("Launch.Fix.Runtime", () => RuntimeRequested?.Invoke(this, gameId)),
            LaunchError.ExecutableNotFound or LaunchError.WorkingDirectoryNotFound or LaunchError.InvalidArguments
                => ("Launch.Fix.Settings", () => LaunchSettingsRequested?.Invoke(this, gameId)),
            _ => null,
        };
        if (fix is { } found)
        {
            _shell.Error(Localizer.Instance.Format(title), Localizer.Instance.Format(detail), Localizer.Instance[found.Label], found.Open);
        }
        else
        {
            _shell.Error(title, detail);
        }
    }

    /// <summary>
    /// Before the first Proton launch: install umu and its runtime as a visible task, then start the
    /// game (docs/modules/02-runners.md §7.1). If that fails the game still starts, without umu;
    /// if the user cancels it (from the launch button or the task panel), the game does not start.
    /// </summary>
    /// <returns>False when the user canceled.</returns>
    private async Task<bool> PrepareUmuAsync(Guid gameId)
    {
        if (_umu is null || _prefixes is null || await _library.GetAsync(gameId) is not { Kind: GameKind.Translated } game)
        {
            return true;
        }

        RunnerLaunchContext? context;
        try
        {
            context = await _prefixes.GetContextAsync(game);
        }
        catch (LaunchException)
        {
            return true; // reported by the launch itself
        }

        if (context is null || !_umu.IsNeeded(context.Runner))
        {
            return true;
        }

        _shell.Info(Localizer.Instance["Launch.Umu.Preparing"]);
        var task = _umu.Enqueue(context.Runner);
        PreparationChanged?.Invoke(this, (gameId, task));
        try
        {
            var state = await task.Completion;
            if (state == BackgroundTaskState.Canceled)
            {
                LogPreparationCanceled(game.Title);
                return false;
            }

            if (state != BackgroundTaskState.Succeeded)
            {
                _shell.Warning(Localizer.Instance["Launch.Umu.Failed"], UiShell.Describe(task.Error));
            }

            return true;
        }
        finally
        {
            PreparationChanged?.Invoke(this, (gameId, null));
        }
    }

    public Task StopAsync(GameItemViewModel item) => _sessions.StopAsync(item.Id);

    public Task ToggleFavoriteAsync(GameItemViewModel item) =>
        SaveAsync(item.Game, g => g.IsFavorite = !g.IsFavorite);

    public Task ToggleHiddenAsync(GameItemViewModel item) =>
        SaveAsync(item.Game, g => g.IsHidden = !g.IsHidden);

    public void ConfirmRemove(GameItemViewModel item) =>
        _shell.ShowDialog(dialog => new RemoveGameDialogViewModel(
            dialog,
            item.Game,
            _prefixes is not null && item.Game.PrefixId is not null,
            _saves.HasBackups(item.Id) ? _saves.DirectoryOf(item.Id) : null,
            (deleteFiles, deletePrefix) => RemoveAsync(item, deleteFiles, deletePrefix)));

    private async Task RemoveAsync(GameItemViewModel item, bool deleteFiles, bool deletePrefix)
    {
        if (_sessions.GetActive(item.Id) is not null)
        {
            _shell.Error(LocalizableText.Of("Launch.Error.AlreadyRunning"));
            return;
        }

        try
        {
            if (deleteFiles || deletePrefix)
            {
                // The latest saves go into a backup first; when that fails, nothing is deleted.
                await _saves.BackupAsync(item.Id, Core.Saves.SaveBackupTrigger.Manual);
            }

            if (_prefixes is not null)
            {
                // Keep the files unless asked: prefixes hold save games.
                await _prefixes.DeleteDedicatedAsync(item.Game, deletePrefix);
            }

            await _library.DeleteAsync(item.Id, deleteFiles);
            _shell.Success(Format.Text("Remove.Done", ("title", item.Title)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or RunnerException)
        {
            _shell.Error(Localizer.Instance["Remove.DeleteFilesUnsafe"], ex.Message);
        }
    }

    private async Task SaveAsync(Game game, Action<Game> change)
    {
        var copy = await _library.GetAsync(game.Id);
        if (copy is null)
        {
            return;
        }

        change(copy);
        await _library.UpdateAsync(copy);
    }

    private async Task OnSessionEndedAsync(SessionEndedEventArgs e)
    {
        var game = await _library.GetAsync(e.GameId);
        var title = game?.Title ?? string.Empty;
        var problem = e.Findings.FirstOrDefault(f => f.IsCrash) ?? e.Findings.LastOrDefault(f => f.ExplainsExit) ?? e.Findings.FirstOrDefault(f => f.IsProblem);
        if (problem is { Kind: LaunchFindingKind.PathCharacters } && game is { Kind: GameKind.Translated })
        {
            var gameId = e.GameId;
            _shell.Warning(
                Format.Text("Launch.Problems", ("title", title)),
                Localizer.Instance.Format(problem.Message),
                Localizer.Instance["Launch.Fix.AsciiPath"],
                () => UseAsciiPathAsync(gameId).Forget());
        }
        else if (problem is not null && (e.Reason != MonitorEndReason.NeverStarted || problem.Kind != LaunchFindingKind.EarlyExit))
        {
            // The launch log explains it; the toast leads there (docs/modules/05-launch-and-tracking.md §7).
            var gameId = e.GameId;
            _shell.Warning(
                Format.Text(problem.IsCrash ? "Launch.Crashed" : "Launch.Problems", ("title", title)),
                Localizer.Instance.Format(problem.Message),
                Localizer.Instance["Launch.ViewLog"],
                () => ShowLogs(gameId));
        }
        else if (e.Reason != MonitorEndReason.NeverStarted && e.Findings.FirstOrDefault(f => f.Kind == LaunchFindingKind.QuickExit) is { } quick)
        {
            // Maybe the user closed it, maybe it could not start: no alarm, but the way to the log.
            var gameId = e.GameId;
            _shell.Info(
                Format.Text("Launch.EndedQuickly", ("title", title)),
                Localizer.Instance.Format(quick.Message),
                Localizer.Instance["Launch.ViewLog"],
                () => ShowLogs(gameId));
        }
        else if (e.Session is { State: SessionState.Completed } session)
        {
            _shell.Info(Format.Text("Launch.Ended", ("title", title), ("duration", Format.Duration(session.DurationSeconds))));
        }
        else if (e.Reason == MonitorEndReason.NeverStarted && e.LogPath.Length > 0)
        {
            var gameId = e.GameId;
            _shell.Error(Format.Text("Launch.NeverStarted", ("title", title)), null, Localizer.Instance["Launch.ViewLog"], () => ShowLogs(gameId));
        }

        // Play time and last-played changed in the database.
        await _library.RefreshAsync(e.GameId);
    }

    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Information, Message = "「{Title}」 not started: the runtime preparation was canceled")]
    private partial void LogPreparationCanceled(string title);
}
