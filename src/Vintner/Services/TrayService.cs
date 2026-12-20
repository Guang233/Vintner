using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.ViewModels.Library;

namespace Vintner.Services;

/// <summary>What one line of the tray menu is.</summary>
internal enum TrayEntryKind
{
    Heading,

    /// <summary>A running game: a submenu to show it or stop it.</summary>
    Running,

    /// <summary>A recently played game: clicking starts it.</summary>
    Recent,
    Open,
    Quit,
    Separator,
}

internal sealed record TrayEntry(TrayEntryKind Kind, string Text = "", Guid GameId = default);

/// <summary>
/// The tray icon (docs/06-ui-design.md §4.11): its menu lists the running games (show or stop
/// each), the five most recently played ones (click to start), opening Vintner and quitting.
/// Clicking the icon opens the window. The menu follows the library, the running games and the
/// interface language.
/// </summary>
public sealed partial class TrayService : IDisposable
{
    /// <summary>Recently played games in the menu.</summary>
    internal const int RecentCount = 5;

    private readonly BackgroundMode _background;
    private readonly GameSessionService _sessions;
    private readonly LibraryService _library;
    private readonly GameActions _actions;
    private readonly ILogger<TrayService> _logger;
    private readonly NativeMenu _menu = new();
    private TrayIcon? _icon;
    private bool _refreshQueued;

    public TrayService(BackgroundMode background, GameSessionService sessions, LibraryService library, GameActions actions, ILogger<TrayService> logger)
    {
        _background = background;
        _sessions = sessions;
        _library = library;
        _actions = actions;
        _logger = logger;
    }

    /// <summary>The menu as it was last built (tests read it).</summary>
    internal IReadOnlyList<TrayEntry> Entries { get; private set; } = [];

    /// <summary>The tooltip of the icon.</summary>
    internal string ToolTip { get; private set; } = "Vintner";

    /// <summary>Puts the icon in the tray of <paramref name="application"/> and keeps its menu current.</summary>
    public void Attach(Application application)
    {
        ArgumentNullException.ThrowIfNull(application);
        _icon = new TrayIcon
        {
            Icon = new WindowIcon(AppIcon.Tray),
            ToolTipText = ToolTip,
            Menu = _menu,
            IsVisible = true,
        };
        _icon.Clicked += (_, _) => _background.Show();
        TrayIcon.SetIcons(application, [_icon]);

        _sessions.SessionChanged += (_, _) => Refresh();
        _sessions.SessionEnded += (_, _) => Refresh();
        _library.Changed += (_, _) => Refresh();
        Localizer.Instance.CultureChanged += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Rebuilds the menu soon (several changes at once rebuild it once).</summary>
    public void Refresh()
    {
        lock (_menu)
        {
            if (_refreshQueued)
            {
                return;
            }

            _refreshQueued = true;
        }

        Dispatcher.UIThread.Post(() => _ = RebuildAsync());
    }

    internal async Task RebuildAsync()
    {
        lock (_menu)
        {
            _refreshQueued = false;
        }

        IReadOnlyList<Game> games;
        try
        {
            games = await _library.GetAllAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLibraryFailed(ex);
            return;
        }

        var byId = games.ToDictionary(g => g.Id);
        var running = _sessions.Active.Select(s => byId.GetValueOrDefault(s.GameId)).OfType<Game>().ToList();
        Entries = Build(running, games);
        ToolTip = running.Count switch
        {
            0 => "Vintner",
            1 => "Vintner\n" + Format.Text("Tray.Playing", ("game", running[0].Title)),
            _ => "Vintner\n" + Format.Text("Tray.PlayingCount", ("count", running.Count)),
        };

        _menu.Items.Clear();
        foreach (var entry in Entries)
        {
            _menu.Items.Add(Item(entry));
        }

        if (_icon is not null)
        {
            _icon.ToolTipText = ToolTip;
        }
    }

    /// <summary>The menu for these running games and this library.</summary>
    internal static IReadOnlyList<TrayEntry> Build(IReadOnlyList<Game> running, IEnumerable<Game> library)
    {
        var entries = new List<TrayEntry>();
        if (running.Count > 0)
        {
            entries.Add(new TrayEntry(TrayEntryKind.Heading, Localizer.Instance["Tray.Running"]));
            entries.AddRange(running.Select(g => new TrayEntry(TrayEntryKind.Running, g.Title, g.Id)));
            entries.Add(new TrayEntry(TrayEntryKind.Separator));
        }

        var playing = running.Select(g => g.Id).ToHashSet();
        var recent = library
            .Where(g => !g.IsHidden && g.IsInstalled && g.EffectiveLastPlayedAt is not null && !playing.Contains(g.Id))
            .OrderByDescending(g => g.EffectiveLastPlayedAt)
            .Take(RecentCount)
            .ToList();
        if (recent.Count > 0)
        {
            entries.Add(new TrayEntry(TrayEntryKind.Heading, Localizer.Instance["Tray.Recent"]));
            entries.AddRange(recent.Select(g => new TrayEntry(TrayEntryKind.Recent, g.Title, g.Id)));
            entries.Add(new TrayEntry(TrayEntryKind.Separator));
        }

        entries.Add(new TrayEntry(TrayEntryKind.Open, Localizer.Instance["Tray.Open"]));
        entries.Add(new TrayEntry(TrayEntryKind.Quit, Localizer.Instance["Tray.Quit"]));
        return entries;
    }

    private NativeMenuItemBase Item(TrayEntry entry)
    {
        switch (entry.Kind)
        {
            case TrayEntryKind.Separator:
                return new NativeMenuItemSeparator();
            case TrayEntryKind.Heading:
                return new NativeMenuItem(Label(entry.Text)) { IsEnabled = false };
            case TrayEntryKind.Running:
                var show = new NativeMenuItem(Localizer.Instance["Tray.ShowGame"]);
                show.Click += (_, _) => ShowGame(entry.GameId);
                var stop = new NativeMenuItem(Localizer.Instance["Tray.StopGame"]);
                stop.Click += (_, _) => _ = StopAsync(entry);
                return new NativeMenuItem(Label(entry.Text)) { Menu = [show, stop] };
            default:
                var item = new NativeMenuItem(Label(entry.Text));
                item.Click += (_, _) => Run(entry);
                return item;
        }
    }

    internal void Run(TrayEntry entry)
    {
        switch (entry.Kind)
        {
            case TrayEntryKind.Recent:
                _ = LaunchAsync(entry);
                break;
            case TrayEntryKind.Running:
                ShowGame(entry.GameId);
                break;
            case TrayEntryKind.Open:
                _background.Show();
                break;
            case TrayEntryKind.Quit:
                _background.Quit();
                break;
        }
    }

    // The window stays in the tray; only a problem with the start brings it back.
    private async Task LaunchAsync(TrayEntry entry)
    {
        LogLaunch(entry.Text);
        using (UiShell.RevealProblems())
        {
            await _actions.LaunchAsync(entry.GameId, null);
        }
    }

    private void ShowGame(Guid gameId)
    {
        _background.Show();
        _actions.ShowDetails(gameId);
    }

    private async Task StopAsync(TrayEntry entry)
    {
        LogStop(entry.Text);
        await _sessions.StopAsync(entry.GameId);
    }

    public void Dispose() => _icon?.Dispose();

    // Menus read "_" as the start of a keyboard shortcut; a title's own "_" is doubled to stay one.
    internal static string Label(string text) => text.Replace("_", "__", StringComparison.Ordinal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Launching 「{Game}」 from the tray")]
    private partial void LogLaunch(string game);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stopping 「{Game}」 from the tray")]
    private partial void LogStop(string game);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the library for the tray menu")]
    private partial void LogLibraryFailed(Exception exception);
}
