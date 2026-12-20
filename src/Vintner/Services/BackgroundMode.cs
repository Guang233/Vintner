using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using Vintner.Core.Library;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.ViewModels.Dialogs;

namespace Vintner.Services;

/// <summary>
/// Running in the background (docs/06-ui-design.md §4.11): closing the main window hides it and
/// keeps Vintner in the tray, tracking play time and finishing downloads, as long as the desktop
/// has a tray and the user wants it. Otherwise closing quits; quitting while games run or tasks
/// work asks first, from the window as much as from the tray.
/// </summary>
public sealed partial class BackgroundMode
{
    private readonly ISettingsService _settings;
    private readonly ITrayHost _tray;
    private readonly GameSessionService _sessions;
    private readonly LibraryService _library;
    private readonly ITaskQueue _tasks;
    private readonly UiShell _shell;
    private readonly ILogger<BackgroundMode> _logger;
    private Window? _window;
    private bool _quitting;

    public BackgroundMode(
        ISettingsService settings,
        ITrayHost tray,
        GameSessionService sessions,
        LibraryService library,
        ITaskQueue tasks,
        UiShell shell,
        ILogger<BackgroundMode> logger)
    {
        _settings = settings;
        _tray = tray;
        _sessions = sessions;
        _library = library;
        _tasks = tasks;
        _shell = shell;
        _logger = logger;
        _shell.RevealRequested += (_, _) => Dispatcher.UIThread.Post(Show);
        _tray.AvailabilityChanged += (_, _) => Dispatcher.UIThread.Post(OnTrayChanged);
    }

    /// <summary>The main window is hidden, Vintner lives in the tray.</summary>
    public bool IsInTray => _window is { IsVisible: false } && !_quitting;

    /// <summary>Whether closing the window now would keep Vintner running.</summary>
    public bool ClosesToTray => HidesOnClose(_settings.Current, _tray.IsAvailable, WindowCloseReason.WindowClosing);

    /// <summary>Raised when the window is hidden to the tray or comes back.</summary>
    public event EventHandler? Changed;

    /// <summary>Takes over closing <paramref name="window"/>, the main window.</summary>
    public void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
        window.Closing += OnClosing;
    }

    /// <summary>A user's close (button, Alt+F4, the window manager) hides the window instead of closing it.</summary>
    internal static bool HidesOnClose(AppSettings settings, bool trayAvailable, WindowCloseReason reason) =>
        reason is WindowCloseReason.WindowClosing or WindowCloseReason.Undefined && settings.Tray.CloseToTray && trayAvailable;

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // Signing out or shutting down the system never waits for an answer.
        if (_quitting || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            return;
        }

        if (HidesOnClose(_settings.Current, _tray.IsAvailable, e.CloseReason))
        {
            e.Cancel = true;
            if (_settings.Current.Tray.CloseAsked)
            {
                Hide();
            }
            else
            {
                AskOnFirstClose();
            }

            return;
        }

        if (Busy() is { } busy)
        {
            e.Cancel = true;
            ConfirmQuit(busy);
        }
    }

    // A window that vanishes without a word looks like Vintner quit (or crashed); the first
    // time, it says where it goes and lets the user choose. Canceling asks again next time.
    private void AskOnFirstClose()
    {
        LogAskingOnClose();
        _shell.ShowDialog(dialog => new CloseChoiceDialogViewModel(dialog, async keepInTray =>
        {
            await _settings.UpdateAsync(s => s with { Tray = s.Tray with { CloseToTray = keepInTray, CloseAsked = true } });
            LogCloseChosen(keepInTray);
            if (keepInTray)
            {
                Hide();
            }
            else
            {
                Quit();
            }
        }));
    }

    /// <summary>Hides the window; Vintner keeps running in the tray.</summary>
    public void Hide()
    {
        if (_window is not { IsVisible: true } window)
        {
            return;
        }

        window.Hide();
        var (games, tasks) = (_sessions.Active.Count, WorkingTasks());
        LogHidden(games, tasks);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Brings the window back (from the tray, minimized or behind others).</summary>
    public void Show()
    {
        if (_window is not { } window || _quitting)
        {
            return;
        }

        var wasHidden = !window.IsVisible;
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        // A window started straight to the tray becomes the main window when it first shows.
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: null } desktop)
        {
            desktop.MainWindow = window;
        }

        window.Show();
        window.Activate();
        if (wasHidden)
        {
            LogShown();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Quits Vintner, asking first when games are running or tasks are working.</summary>
    public void Quit()
    {
        if (Busy() is { } busy)
        {
            Show();
            ConfirmQuit(busy);
        }
        else
        {
            Exit();
        }
    }

    // The tray went away while the window was hidden (the panel crashed or was turned off): the
    // window comes back, minimized, so Vintner can still be reached.
    private void OnTrayChanged()
    {
        if (!_tray.IsAvailable && _window is { IsVisible: false } window && !_quitting)
        {
            LogTrayLost();
            window.WindowState = WindowState.Minimized;
            window.Show();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed record Work(IReadOnlyList<Guid> Games, int Tasks);

    private Work? Busy()
    {
        var games = _sessions.Active.Select(s => s.GameId).ToList();
        var tasks = WorkingTasks();
        return games.Count == 0 && tasks == 0 ? null : new Work(games, tasks);
    }

    private int WorkingTasks() => _tasks.Tasks.Count(t => !t.IsFinished);

    private void ConfirmQuit(Work busy) => _ = ConfirmQuitAsync(busy);

    private async Task ConfirmQuitAsync(Work busy)
    {
        var message = new List<string>();
        if (busy.Games.Count == 1)
        {
            var title = (await _library.GetAsync(busy.Games[0]))?.Title ?? string.Empty;
            message.Add(Format.Text("Exit.GameRunning", ("game", title)));
        }
        else if (busy.Games.Count > 1)
        {
            message.Add(Format.Text("Exit.GamesRunning", ("count", busy.Games.Count)));
        }

        if (busy.Tasks > 0)
        {
            message.Add(Format.Text("Exit.TasksRunning", ("count", busy.Tasks)));
        }

        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Localizer.Instance["Exit.Title"],
            string.Join("\n\n", message),
            Localizer.Instance["Exit.Confirm"],
            _ =>
            {
                Exit();
                return Task.CompletedTask;
            },
            isDanger: false));
    }

    private void Exit()
    {
        _quitting = true;
        var (games, tasks) = (_sessions.Active.Count, WorkingTasks());
        LogQuit(games, tasks);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
        else
        {
            _window?.Close();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Window hidden to the tray ({Games} games running, {Tasks} tasks working)")]
    private partial void LogHidden(int games, int tasks);

    [LoggerMessage(Level = LogLevel.Information, Message = "First close: asking whether closing keeps Vintner in the tray")]
    private partial void LogAskingOnClose();

    [LoggerMessage(Level = LogLevel.Information, Message = "Closing the window keeps Vintner in the tray from now on: {KeepInTray}")]
    private partial void LogCloseChosen(bool keepInTray);

    [LoggerMessage(Level = LogLevel.Information, Message = "Window shown from the tray")]
    private partial void LogShown();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The tray went away while the window was hidden; showing it minimized")]
    private partial void LogTrayLost();

    [LoggerMessage(Level = LogLevel.Information, Message = "Quitting ({Games} games still running, {Tasks} tasks canceled)")]
    private partial void LogQuit(int games, int tasks);
}
