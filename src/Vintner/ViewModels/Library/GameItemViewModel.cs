using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Appearance;
using Vintner.Core.Games;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Library;

public enum RunState
{
    Idle,
    Launching,
    Running,
}

/// <summary>A game as shown in the library grid/list and the detail header.</summary>
public sealed partial class GameItemViewModel : ViewModelBase
{
    private readonly GameActions _actions;
    private ActiveSession? _session;

    public GameItemViewModel(Game game, GameActions actions, ActiveSession? session)
    {
        _actions = actions;
        Game = game;
        _session = session;
        (CoverBrush, HeroBrush) = CreateBrushes(game.Title);
    }

    public Game Game { get; private set; }

    public Guid Id => Game.Id;

    public string Title => Game.Title;

    public string Initials => MakeInitials(Game.Title);

    public IBrush CoverBrush { get; private set; }

    public IBrush HeroBrush { get; private set; }

    public bool IsFavorite => Game.IsFavorite;

    public bool IsHidden => Game.IsHidden;

    public bool IsTranslated => Game.Kind == GameKind.Translated;

    public string KindText => Localizer.Instance[$"Game.Kind.{Game.Kind}"];

    public string StatusText => Localizer.Instance[$"Game.Status.{Game.Status}"];

    public string PlaytimeText => Game.PlaytimeSeconds > 0 ? Format.Duration(Game.PlaytimeSeconds) : Localizer.Instance["Game.Playtime.Never"];

    public string LastPlayedText => Game.LastPlayedAt is { } last ? Format.RelativeDate(last) : "—";

    /// <summary>Second line under the cover: play time, or "Running 0:12:34".</summary>
    public string Subtitle => State switch
    {
        RunState.Running => $"{Localizer.Instance["Launch.Running"]} · {RunningClock}",
        RunState.Launching => Localizer.Instance["Launch.Launching"],
        _ => PlaytimeText,
    };

    public RunState State => _session switch
    {
        null => RunState.Idle,
        { Phase: MonitorPhase.Running } => RunState.Running,
        { Phase: MonitorPhase.Launching } => RunState.Launching,
        _ => RunState.Idle,
    };

    public bool IsIdle => State == RunState.Idle;

    public bool IsLaunching => State == RunState.Launching;

    public bool IsRunning => State == RunState.Running;

    public bool IsActive => State != RunState.Idle;

    public string RunningClock => _session is { } s ? Format.Clock(s.PlayedDuration(DateTimeOffset.UtcNow)) : string.Empty;

    public bool CanLaunch => IsIdle && LaunchBlockedReason is null;

    /// <summary>Why the game cannot be launched (tooltip), or null.</summary>
    public string? LaunchBlockedReason => Game.Kind switch
    {
        GameKind.Translated when !OperatingSystem.IsLinux() => Localizer.Instance["Launch.Error.RunnerRequired"],
        GameKind.Steam => Localizer.Instance["Launch.Error.SteamNotSupported"],
        _ => null,
    };

    public string FavoriteMenuText => Localizer.Instance[IsFavorite ? "Game.Menu.Unfavorite" : "Game.Menu.Favorite"];

    public string HiddenMenuText => Localizer.Instance[IsHidden ? "Game.Menu.Unhide" : "Game.Menu.Hide"];

    public void Update(Game game)
    {
        var titleChanged = game.Title != Game.Title;
        Game = game;
        if (titleChanged)
        {
            (CoverBrush, HeroBrush) = CreateBrushes(game.Title);
        }

        OnPropertyChanged(string.Empty);
    }

    public void UpdateSession(ActiveSession? session)
    {
        _session = session?.Phase == MonitorPhase.Ended ? null : session;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Called every second while running to refresh the clock.</summary>
    public void Tick()
    {
        if (IsRunning)
        {
            OnPropertyChanged(nameof(RunningClock));
            OnPropertyChanged(nameof(Subtitle));
        }
    }

    public void RefreshTexts() => OnPropertyChanged(string.Empty);

    [RelayCommand]
    private Task Launch() => _actions.LaunchAsync(this, null);

    [RelayCommand]
    private Task Stop() => _actions.StopAsync(this);

    [RelayCommand]
    private void ShowDetails() => _actions.ShowDetails(this);

    [RelayCommand]
    private Task ToggleFavorite() => _actions.ToggleFavoriteAsync(this);

    [RelayCommand]
    private Task ToggleHidden() => _actions.ToggleHiddenAsync(this);

    [RelayCommand]
    private void OpenFolder() => UiShell.OpenFolder(Game.InstallDirectory);

    [RelayCommand]
    private void Remove() => _actions.ConfirmRemove(this);

    internal static string MakeInitials(string title)
    {
        var words = title.Split([' ', '-', '_', ':', '・'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "?";
        }

        var first = words[0];

        // CJK titles: first two characters read better than initials.
        if (first.Length > 0 && !char.IsAscii(first[0]))
        {
            return new string(first.EnumerateRunes().Take(2).SelectMany(r => r.ToString()).ToArray());
        }

        var letters = words.Where(w => char.IsLetterOrDigit(w[0])).Take(2).Select(w => char.ToUpperInvariant(w[0]));
        var result = new string(letters.ToArray());
        return result.Length > 0 ? result : first[..1];
    }

    /// <summary>Deterministic placeholder artwork derived from the title (until covers arrive in M3).</summary>
    private static (IBrush Cover, IBrush Hero) CreateBrushes(string title)
    {
        var hash = 17;
        foreach (var c in title)
        {
            hash = unchecked((hash * 31) + c);
        }

        var hue = Math.Abs(hash % 360);
        var top = AccentPalette.FromHsl(hue, 0.45, 0.45);
        var bottom = AccentPalette.FromHsl((hue + 40) % 360, 0.55, 0.25);

        LinearGradientBrush Make(RelativePoint start, RelativePoint end) => new()
        {
            StartPoint = start,
            EndPoint = end,
            GradientStops =
            {
                new GradientStop(Color.FromRgb(top.R, top.G, top.B), 0),
                new GradientStop(Color.FromRgb(bottom.R, bottom.G, bottom.B), 1),
            },
        };

        return (
            Make(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 1, RelativeUnit.Relative)),
            Make(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 0, RelativeUnit.Relative)));
    }
}
