using Avalonia.Threading;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Library;

/// <summary>
/// Game commands shared by the library grid, list and detail page, plus user-facing
/// notifications when sessions end.
/// </summary>
public sealed class GameActions
{
    private readonly LibraryService _library;
    private readonly GameSessionService _sessions;
    private readonly UiShell _shell;
    private readonly PrefixService? _prefixes;

    public GameActions(LibraryService library, GameSessionService sessions, UiShell shell, PrefixService? prefixes = null)
    {
        _library = library;
        _sessions = sessions;
        _shell = shell;
        _prefixes = prefixes;
        _sessions.SessionEnded += (_, e) => Dispatcher.UIThread.Post(() => _ = OnSessionEndedAsync(e));
    }

    /// <summary>Raised when the user asks to open a game's detail page.</summary>
    public event EventHandler<Guid>? DetailsRequested;

    public void ShowDetails(GameItemViewModel item) => DetailsRequested?.Invoke(this, item.Id);

    public async Task LaunchAsync(GameItemViewModel item, Guid? profileId)
    {
        try
        {
            await _sessions.LaunchAsync(item.Id, profileId);
        }
        catch (LaunchException ex)
        {
            _shell.Error(LocalizableText.Of("Launch.Error.Title"), ex.UserMessage ?? LocalizableText.Of("Launch.Error.StartFailed", ("detail", ex.Message)));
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
        if (e.Session is { State: SessionState.Completed } session)
        {
            _shell.Info(Format.Text("Launch.Ended", ("title", title), ("duration", Format.Duration(session.DurationSeconds))));
        }
        else if (e.Reason == MonitorEndReason.NeverStarted && e.LogPath.Length > 0)
        {
            _shell.Error(Format.Text("Launch.NeverStarted", ("title", title)));
        }

        // Play time and last-played changed in the database.
        await _library.RefreshAsync(e.GameId);
    }
}
