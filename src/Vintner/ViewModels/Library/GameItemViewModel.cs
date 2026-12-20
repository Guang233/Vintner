using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Appearance;
using Vintner.Core.Games;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Library;

public enum RunState
{
    Idle,

    /// <summary>Waiting on a task the launch needs first (installing umu and its runtime).</summary>
    Preparing,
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
        LoadCoverAsync().Forget();
    }

    /// <summary>Decoded cover (null until loaded, or when the game has none).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCoverImage), nameof(ShowPlaceholder))]
    public partial Bitmap? CoverImage { get; set; }

    public bool HasCoverImage => CoverImage is not null;

    public bool ShowPlaceholder => CoverImage is null;

    /// <summary>NSFW covers are blurred by default (docs/modules/06-metadata.md §7).</summary>
    public bool IsCoverBlurred => Game.Cover?.IsNsfw == true && _actions.NsfwMode == NsfwMode.Blur;

    /// <summary>The match needs the user's confirmation.</summary>
    public bool IsPendingMatch => Game.MetadataStatus == MetadataStatus.Pending;

    private string? CoverSource => Game.Cover?.IsNsfw == true && _actions.NsfwMode == NsfwMode.Hide ? null : Game.Cover?.Display;

    private async Task LoadCoverAsync()
    {
        var source = CoverSource;
        var bitmap = source is null ? null : await _actions.Images.LoadAsync(source, 336);
        if (source == CoverSource)
        {
            CoverImage = bitmap;
        }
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

    /// <summary>The first developer, for the list's developer column ("—" when unknown).</summary>
    public string DeveloperText => Game.Developers.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d)) ?? "—";

    public bool IsSteam => Game.Kind == GameKind.Steam;

    public bool IsNotInstalled => !Game.IsInstalled;

    /// <summary>Play time under the effective source (docs/modules/08-playtime.md §3).</summary>
    public PlaytimeSummary Playtime => SteamPlaytimeRules.Summarize(Game, _actions.PlaytimeMode);

    /// <summary>Seconds used for sorting.</summary>
    public long SortPlaytimeSeconds => Playtime.PrimarySeconds;

    public string PlaytimeText
    {
        get
        {
            var playtime = Playtime;
            if (playtime.ShowsBoth && playtime.VintnerSeconds > 0 && playtime.SteamSeconds != playtime.VintnerSeconds)
            {
                return Format.Text(
                    "Game.Playtime.Both",
                    ("steam", Format.Duration(playtime.SteamSeconds!.Value)),
                    ("vintner", Format.Duration(playtime.VintnerSeconds)));
            }

            return playtime.PrimarySeconds > 0 ? Format.Duration(playtime.PrimarySeconds) : Localizer.Instance["Game.Playtime.Never"];
        }
    }

    public string LastPlayedText => Game.EffectiveLastPlayedAt is { } last ? Format.RelativeDate(last) : "—";

    /// <summary>Second line under the cover: play time, or the clock of the running session (shown in green).</summary>
    public string Subtitle => State switch
    {
        RunState.Running => RunningClock,
        RunState.Preparing => Localizer.Instance["Launch.Preparing"],
        RunState.Launching => LaunchingText,
        _ => PlaytimeText,
    };

    /// <summary>While launching: Steam games wait for Steam to start them, others are starting.</summary>
    public string LaunchingText => Localizer.Instance[IsSteam ? "Launch.WaitingForSteam" : "Launch.Launching"];

    public RunState State => _session switch
    {
        null when Preparation is not null => RunState.Preparing,
        null => RunState.Idle,
        { Phase: MonitorPhase.Running } => RunState.Running,
        { Phase: MonitorPhase.Launching } => RunState.Launching,
        _ => RunState.Idle,
    };

    public bool IsIdle => State == RunState.Idle;

    public bool IsPreparing => State == RunState.Preparing;

    /// <summary>The task the launch waits on; set by the library page from <see cref="GameActions.PreparationChanged"/>.</summary>
    public Core.Tasks.BackgroundTask? Preparation
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field?.Changed -= OnPreparationChanged;
            field = value;
            field?.Changed += OnPreparationChanged;
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>0 to 100; the launch button fills as the preparation goes.</summary>
    public double PreparationPercent => (Preparation?.Progress ?? 0) * 100;

    public bool IsPreparationIndeterminate => Preparation is { Progress: null };

    public string PreparationPercentText => Preparation?.Progress is { } progress
        ? progress.ToString("P0", Localizer.Instance.Culture)
        : string.Empty;

    private void OnPreparationChanged(object? sender, EventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        OnPropertyChanged(nameof(PreparationPercent));
        OnPropertyChanged(nameof(IsPreparationIndeterminate));
        OnPropertyChanged(nameof(PreparationPercentText));
    });

    /// <summary>Cancels the preparation; the game then does not start.</summary>
    [RelayCommand]
    private void CancelPreparation() => Preparation?.Cancel();

    public bool IsLaunching => State == RunState.Launching;

    public bool IsRunning => State == RunState.Running;

    public bool IsActive => State != RunState.Idle;

    public string RunningClock => _session is { } s ? Format.Clock(s.PlayedDuration(DateTimeOffset.UtcNow)) : string.Empty;

    public bool CanLaunch => IsIdle && LaunchBlockedReason is null;

    /// <summary>Why the game cannot be launched (tooltip), or null.</summary>
    public string? LaunchBlockedReason => Game.Kind switch
    {
        GameKind.Translated when !OperatingSystem.IsLinux() => Localizer.Instance["Launch.Error.RunnerRequired"],
        GameKind.Steam when !Game.IsInstalled => Localizer.Instance["Launch.Error.NotInstalled"],
        _ => null,
    };

    public string FavoriteMenuText => Localizer.Instance[IsFavorite ? "Game.Menu.Unfavorite" : "Game.Menu.Favorite"];

    public string HiddenMenuText => Localizer.Instance[IsHidden ? "Game.Menu.Unhide" : "Game.Menu.Hide"];

    public void Update(Game game)
    {
        var titleChanged = game.Title != Game.Title;
        var coverChanged = game.Cover != Game.Cover;
        Game = game;
        if (titleChanged)
        {
            (CoverBrush, HeroBrush) = CreateBrushes(game.Title);
        }

        OnPropertyChanged(string.Empty);
        if (coverChanged)
        {
            LoadCoverAsync().Forget();
        }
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

    public void RefreshTexts()
    {
        OnPropertyChanged(string.Empty);
        LoadCoverAsync().Forget();
    }

    [RelayCommand]
    private Task Launch() => _actions.LaunchAsync(this, null);

    /// <summary>Runs through Wine/Proton, so a debug launch adds detail to the launch log.</summary>
    public bool CanDebugLaunch => IsTranslated && CanLaunch;

    [RelayCommand]
    private Task DebugLaunch() => _actions.LaunchAsync(Id, null, debug: true);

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

    [RelayCommand]
    private void ManageCollections() => _actions.ManageCollections(this);

    [RelayCommand]
    private Task CreateMenuShortcut() => _actions.CreateShortcutAsync(this, Core.Platform.ShortcutLocation.Menu);

    [RelayCommand]
    private Task CreateDesktopShortcut() => _actions.CreateShortcutAsync(this, Core.Platform.ShortcutLocation.Desktop);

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
