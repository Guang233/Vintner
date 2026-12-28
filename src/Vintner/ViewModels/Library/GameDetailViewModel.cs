using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Runtime;

namespace Vintner.ViewModels.Library;

/// <summary>A finished session. Time estimated from Steam can be removed but not changed.</summary>
public sealed record SessionRow(PlaySession Session, string Started, string Duration, string Note)
{
    public bool CanEdit => Session.Source != SessionSource.SteamDelta;
}

public sealed record StatFact(string Label, string Value);

public sealed record LogRow(LaunchLogInfo Info, string Name);

/// <summary>A problem found in a launch log, with the lines (call stack) it is based on.</summary>
public sealed record FindingRow(string Message, string? Evidence, bool IsCrash, IReadOnlyList<FindingAction> Actions)
{
    public bool HasActions => Actions.Count > 0;

    public bool HasEvidence => !string.IsNullOrEmpty(Evidence);
}

/// <summary>What the user can do about a finding, as a button on its card.</summary>
public sealed record FindingAction(string Label, System.Windows.Input.ICommand Command);

/// <summary>A linked metadata entry, e.g. "VNDB v562".</summary>
public sealed record MetadataLinkRow(MetadataLink Link)
{
    public string Text => Format.Parenthetical(Link.Provider.ToString(), Link.ExternalId);

    public string Url => Link.Provider switch
    {
        MetadataProviderId.Vndb => "https://vndb.org/" + Link.ExternalId,
        MetadataProviderId.Bangumi => "https://bgm.tv/subject/" + Link.ExternalId,
        MetadataProviderId.Steam => "https://store.steampowered.com/app/" + Link.ExternalId,
        _ => string.Empty,
    };
}

/// <summary>Game detail page.</summary>
public sealed partial class GameDetailViewModel : ViewModelBase
{
    private readonly LibraryService _library;
    private readonly IPlaySessionRepository _sessionRepository;
    private readonly GameSessionService _sessions;
    private readonly LaunchLogStore _logs;
    private readonly GameActions _actions;
    private readonly UiShell _shell;
    private readonly ISettingsService? _settings;
    private readonly MetadataService _metadata;
    private readonly Core.Statistics.StatisticsService? _statistics;

    public GameDetailViewModel(
        GameItemViewModel item,
        LibraryService library,
        IPlaySessionRepository sessionRepository,
        GameSessionService sessions,
        LaunchLogStore logs,
        GameActions actions,
        UiShell shell,
        MetadataService metadata,
        IServiceProvider services)
    {
        Item = item;
        _metadata = metadata;
        _statistics = (Core.Statistics.StatisticsService?)services.GetService(typeof(Core.Statistics.StatisticsService));
        _library = library;
        _sessionRepository = sessionRepository;
        _sessions = sessions;
        _logs = logs;
        _actions = actions;
        _shell = shell;
        Statuses = Enum.GetValues<PlayStatus>().Select(s => OptionItem.Localized(s, $"Game.Status.{s}")).ToList();
        _settings = (ISettingsService?)services.GetService(typeof(ISettingsService));
        LoadEditors(item.Game);
        PlaytimeModes = Enum.GetValues<PlaytimeMode>().Select(m => OptionItem.Localized(m, $"Playtime.Mode.{m}")).ToList();
        SelectedPlaytimeMode = PlaytimeModes.First(m => (PlaytimeMode)m.Value == item.Game.PlaytimeMode);
        Runtime = OperatingSystem.IsLinux() && item.Game.Kind != GameKind.Steam
            ? Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<GameRuntimeViewModel>(services, item.Game)
            : null;
        if (Runtime is not null)
        {
            Runtime.LaunchSettingsRequested += (_, _) => ShowLaunchSettings();
            Runtime.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GameRuntimeViewModel.CurrentRunner))
                {
                    ShowLastGoodRunner();
                }
            };
        }

        Saves = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<GameSavesViewModel>(services, item);
        LoadSessionsAsync().Forget();
        LoadLogs();
        LoadMetadataAsync().Forget();
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(GameItemViewModel.State) or nameof(GameItemViewModel.IsIdle))
            {
                OnPropertyChanged(nameof(ShowsPlay));
                OnPropertyChanged(nameof(ShowsInstall));
                OnPropertyChanged(nameof(HasLaunchMenu));
            }
        };
        Profiles.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasLaunchMenu));
    }

    public GameItemViewModel Item { get; }

    // ---- Launch button ----

    /// <summary>Steam games that are not installed offer "Install" instead of "Play".</summary>
    public bool ShowsInstall => Item.IsIdle && Item.IsSteam && Item.IsNotInstalled;

    public bool ShowsPlay => Item.IsIdle && !ShowsInstall;

    /// <summary>The chevron lists the other launch items and the debug launch.</summary>
    public bool HasLaunchMenu => Profiles.Count > 1 || CanDebugLaunch;

    /// <summary>The pencil in the hero: the information fields are on the overview tab.</summary>
    [RelayCommand]
    private void EditInfo()
    {
        SelectedTabIndex = 0;
        IsEditingInfo = true;
    }

    /// <summary>The overview shows the information as text; the pencil turns it into fields.</summary>
    [ObservableProperty]
    public partial bool IsEditingInfo { get; set; }

    public string? DescriptionText => Item.Game.Description;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Item.Game.Description);

    /// <summary>Descriptions that may not fit in four lines get a "show all" button.</summary>
    public bool IsDescriptionLong => Item.Game.Description is { } text && (text.Length > 200 || text.Count(c => c == '\n') >= 4);

    public string? NotesText => Item.Game.Notes;

    public bool HasNotes => !string.IsNullOrWhiteSpace(Item.Game.Notes);

    public bool HasTags => Item.Game.Tags.Count > 0;

    /// <summary>Long descriptions show a few lines until expanded.</summary>
    [ObservableProperty]
    public partial bool IsDescriptionExpanded { get; set; }

    [RelayCommand]
    private void ToggleDescription() => IsDescriptionExpanded = !IsDescriptionExpanded;

    /// <summary>The release year for the facts under the hero, or null.</summary>
    public string? ReleaseYearText => Item.Game.ReleaseDate is { Length: >= 4 } date ? date[..4] : null;

    // ---- Metadata ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHeroImage))]
    public partial Bitmap? HeroImage { get; set; }

    public bool HasHeroImage => HeroImage is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogoImage))]
    public partial Bitmap? LogoImage { get; set; }

    public bool HasLogoImage => LogoImage is not null;

    public bool IsHeroBlurred => HeroArtwork.For(Item.Game)?.IsNsfw == true && _actions.NsfwMode == NsfwMode.Blur;

    public ObservableCollection<ArtworkRow> Screenshots { get; } = [];

    public bool HasScreenshots => Screenshots.Count > 0;

    public ObservableCollection<MetadataLinkRow> Links { get; } = [];

    public bool HasLinks => Links.Count > 0;

    public bool IsPendingMatch => Item.Game.MetadataStatus == MetadataStatus.Pending;

    public bool IsNotFound => Item.Game.MetadataStatus == MetadataStatus.NotFound;

    public string? ReleaseDateText => Item.Game.ReleaseDate;

    public string DevelopersText => string.Join(", ", Item.Game.Developers);

    public string PublishersText => string.Join(", ", Item.Game.Publishers);

    public IReadOnlyList<string> Tags => Item.Game.Tags;

    public bool HasLockedFields => Item.Game.LockedFields.Count > 0;

    public string LockedFieldsText => string.Join(", ", Item.Game.LockedFields.Select(f => Localizer.Instance[$"Metadata.Field.{f}"]));

    [ObservableProperty]
    public partial bool IsMetadataBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string? EditOriginalTitle { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string? EditReleaseDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string? EditDevelopers { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string? EditTags { get; set; }

    [RelayCommand]
    private void Match() =>
        _shell.ShowDialog(dialog => new MatchDialogViewModel(dialog, _metadata, _actions.Images, Item.Game, _actions.NsfwMode, ApplyMatchAsync));

    [RelayCommand]
    private void PickArtwork(MediaKind kind) =>
        _shell.ShowDialog(dialog => new ArtworkDialogViewModel(dialog, _metadata, _actions.Images, Item.Game, kind, _actions.NsfwMode, _shell));

    /// <summary>A screenshot becomes the background (and stays, as if chosen in the artwork picker).</summary>
    [RelayCommand]
    private Task UseAsHero(ArtworkRow row) =>
        RunMetadataAsync(() => _metadata.SetArtworkAsync(Item.Id, MediaKind.Hero, row.Media), "Metadata.HeroSet");

    [RelayCommand]
    private Task RefreshMetadata() => RunMetadataAsync(() => _metadata.RefreshAsync(Item.Id), "Metadata.Refreshed");

    [RelayCommand]
    private Task Unlink() => RunMetadataAsync(() => _metadata.UnlinkAsync(Item.Id), null);

    [RelayCommand]
    private Task UnlockFields() => SaveAsync(g => g.LockedFields.Clear());

    /// <summary>Shows a screenshot large, with the others before and after it.</summary>
    [RelayCommand]
    private void OpenScreenshot(ArtworkRow row) =>
        _shell.ShowDialog(dialog => new ImageViewerDialogViewModel(dialog, [.. Screenshots], row, _actions.Images));

    [RelayCommand]
    private static void OpenLink(MetadataLinkRow row) => UiShell.OpenUrl(row.Url);

    private Task ApplyMatchAsync(MetadataCandidate candidate) =>
        RunMetadataAsync(() => _metadata.ApplyAsync(Item.Id, candidate), "Metadata.Applied");

    private async Task RunMetadataAsync(Func<Task> action, string? successKey)
    {
        IsMetadataBusy = true;
        try
        {
            await action();
            if (successKey is not null)
            {
                _shell.Success(Localizer.Instance[successKey]);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException
                                       or System.Text.Json.JsonException)
        {
            _shell.Error(ex);
        }
        finally
        {
            IsMetadataBusy = false;
        }
    }

    private async Task LoadMetadataAsync()
    {
        var game = Item.Game;
        OnPropertyChanged(nameof(IsHeroBlurred));
        var hero = HeroArtwork.For(game);
        HeroImage = hero?.IsNsfw == true && _actions.NsfwMode == NsfwMode.Hide ? null : await _actions.Images.LoadAsync(hero?.Display, 1600);
        LogoImage = await _actions.Images.LoadAsync(game.Logo?.Display, 640);

        Screenshots.Clear();
        foreach (var shot in game.Screenshots.Where(s => !(s.IsNsfw && _actions.NsfwMode == NsfwMode.Hide)))
        {
            Screenshots.Add(new ArtworkRow(shot, _actions.Images, _actions.NsfwMode == NsfwMode.Blur, 600));
        }

        Links.Clear();
        foreach (var link in await _metadata.GetLinksAsync(Item.Id))
        {
            Links.Add(new MetadataLinkRow(link));
        }

        OnPropertyChanged(nameof(HasScreenshots));
        OnPropertyChanged(nameof(HasLinks));
    }

    /// <summary>Runner, prefix, locale and wrappers (Linux only).</summary>
    public GameRuntimeViewModel? Runtime { get; }

    public bool HasRuntime => Runtime is not null;

    /// <summary>Save locations and backups.</summary>
    public GameSavesViewModel Saves { get; }

    /// <summary>Raised when the user navigates back to the library.</summary>
    public event EventHandler? CloseRequested;

    public IReadOnlyList<OptionItem> Statuses { get; }

    // ---- Locale Emulator (Windows) ----
    public bool ShowLocaleEmulator => OperatingSystem.IsWindows() && Item.Game.Kind == GameKind.Native;

    public bool UseLocaleEmulator
    {
        get => Item.Game.Settings.Locale is not (null or LaunchSettings.NoLocale);
        set
        {
            if (value != UseLocaleEmulator)
            {
                SaveAsync(g => g.Settings = g.Settings with { Locale = value ? "ja_JP" : null }).Forget();
                OnPropertyChanged();
            }
        }
    }

    public string LocaleEmulatorHint => _actions.LocaleEmulatorConfigured
        ? Localizer.Instance["Detail.LocaleEmulator.Hint"]
        : Localizer.Instance["Detail.LocaleEmulator.NotConfigured"];

    // ---- Steam ----
    public bool IsSteam => Item.IsSteam;

    /// <summary>Launch profiles and settings are managed by Steam for Steam games.</summary>
    public bool HasLaunchSettings => !Item.IsSteam;

    public IReadOnlyList<OptionItem> PlaytimeModes { get; }

    [ObservableProperty]
    public partial OptionItem SelectedPlaytimeMode { get; set; }

    public string SteamPlaytimeText => Item.Game.SteamPlaytimeMinutes is { } minutes ? Format.Duration(minutes * 60L) : "—";

    public string VintnerPlaytimeText => Format.Duration(Item.Game.PlaytimeSeconds);

    public string SteamAppIdText => Item.Game.SteamAppId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    [RelayCommand]
    private void OpenInSteam()
    {
        if (Item.Game.SteamAppId is { } appId)
        {
            UiShell.OpenUrl(SteamService.DetailsUri(appId));
        }
    }

    [RelayCommand]
    private void InstallInSteam()
    {
        if (Item.Game.SteamAppId is { } appId)
        {
            UiShell.OpenUrl(SteamService.InstallUri(appId));
        }
    }

    [RelayCommand]
    private void OpenStorePage()
    {
        if (Item.Game.SteamAppId is { } appId)
        {
            UiShell.OpenUrl(SteamService.StoreUrl(appId));
        }
    }

    partial void OnSelectedPlaytimeModeChanged(OptionItem value)
    {
        if (value.Value is PlaytimeMode mode && mode != Item.Game.PlaytimeMode)
        {
            SaveAsync(g => g.PlaytimeMode = mode).Forget();
        }
    }

    // ---- Information ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string EditTitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string? EditSortTitle { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string? EditNotes { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoDirty))]
    public partial string? EditDescription { get; set; }

    [ObservableProperty]
    public partial OptionItem? SelectedStatus { get; set; }

    [ObservableProperty]
    public partial decimal? Rating { get; set; }

    public bool IsInfoDirty =>
        EditTitle != Item.Game.Title || Normalize(EditSortTitle) != Item.Game.SortTitle
                                     || Normalize(EditNotes) != Item.Game.Notes || Normalize(EditDescription) != Item.Game.Description
                                     || Normalize(EditOriginalTitle) != Item.Game.OriginalTitle
                                     || Normalize(EditReleaseDate) != Item.Game.ReleaseDate
                                     || (Normalize(EditDevelopers) ?? string.Empty) != string.Join(", ", Item.Game.Developers)
                                     || (Normalize(EditTags) ?? string.Empty) != string.Join(", ", Item.Game.Tags);

    public string InstallDirectory => Item.Game.InstallDirectory;

    /// <summary>Steam looks after the folders of its games.</summary>
    public bool CanRelocate => !Item.IsSteam;

    public bool IsFolderMissing => CanRelocate && !Directory.Exists(InstallDirectory);

    [RelayCommand]
    private Task Relocate() => _actions.RelocateAsync(Item.Id);

    public string AddedText => Format.DateTime(Item.Game.AddedAt);

    public string LastPlayedText => Item.Game.EffectiveLastPlayedAt is { } last ? Format.DateTime(last) : "—";

    // ---- Sessions ----
    public ObservableCollection<SessionRow> Sessions { get; } = [];

    [ObservableProperty]
    public partial int SessionCount { get; set; }

    public bool HasSessions => Sessions.Count > 0;

    /// <summary>The latest few, on the overview.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SessionRow> RecentSessions { get; private set; } = [];

    [RelayCommand]
    private void ShowSessions() => SelectedTabIndex = SessionsTabIndex;

    /// <summary>Totals for this game.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<StatFact> PlayFacts { get; set; } = [];

    /// <summary>Cumulative play time per day played.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlaytimeChart))]
    public partial IReadOnlyList<Controls.Charts.LinePoint> PlaytimePoints { get; set; } = [];

    public bool HasPlaytimeChart => PlaytimePoints.Count >= 2;

    public Func<double, string> DurationFormatter { get; } = seconds => Format.Duration((long)seconds);

    public Func<double, string> HoursFormatter { get; } = seconds => seconds <= 0
        ? "0"
        : Format.Text("Stats.Axis.Hours", ("h", (seconds / 3600).ToString("0.#", Localizer.Instance.Culture)));

    // ---- Launch profiles ----
    public ObservableCollection<ProfileEditorViewModel> Profiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedProfile))]
    [NotifyCanExecuteChangedFor(nameof(DeleteProfileCommand), nameof(SetDefaultProfileCommand))]
    public partial ProfileEditorViewModel? SelectedProfile { get; set; }

    public bool HasSelectedProfile => SelectedProfile is not null;

    [ObservableProperty]
    public partial string? ProfileError { get; set; }

    // ---- Logs ----
    public ObservableCollection<LogRow> Logs { get; } = [];

    [ObservableProperty]
    public partial LogRow? SelectedLog { get; set; }

    [ObservableProperty]
    public partial string LogContent { get; set; } = string.Empty;

    public bool HasLogs => Logs.Count > 0;

    /// <summary>What <see cref="LaunchLogAnalyzer"/> found in the selected log.</summary>
    public ObservableCollection<FindingRow> Findings { get; } = [];

    public bool HasFindings => Findings.Count > 0;

    /// <summary>The selected log belongs to the running session and is followed.</summary>
    [ObservableProperty]
    public partial bool IsLogLive { get; set; }

    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; }

    /// <summary>Debug launches only add detail for games run through Wine/Proton.</summary>
    public bool CanDebugLaunch => Item.CanDebugLaunch;

    private long _liveLength = -1;

    public const int LogsTabIndex = 5;

    public const int SessionsTabIndex = 1;

    public const int SavesTabIndex = 4;

    public const int RuntimeTabIndex = 3;

    public const int LaunchSettingsTabIndex = 2;

    public void ShowRuntime()
    {
        if (HasRuntime)
        {
            SelectedTabIndex = RuntimeTabIndex;
        }
    }

    public void ShowLaunchSettings()
    {
        if (HasLaunchSettings)
        {
            SelectedTabIndex = LaunchSettingsTabIndex;
        }
    }

    public void ShowSaves() => SelectedTabIndex = SavesTabIndex;

    /// <summary>Switches to the launch logs (e.g. from a "game crashed" notification).</summary>
    public void ShowLogs()
    {
        LoadLogs();
        SelectedTabIndex = LogsTabIndex;
    }

    public void Tick()
    {
        Item.Tick();
        if (Item.IsRunning)
        {
            FollowRunningLog();
        }
        else if (IsLogLive)
        {
            // The session ended: the diagnosis was appended.
            IsLogLive = false;
            LoadLogs();
        }
    }

    /// <summary>Picks up the new log of a running game and shows output as it is written.</summary>
    private void FollowRunningLog()
    {
        var logs = _logs.List(Item.Id);
        if (logs.Count == 0)
        {
            return;
        }

        var newest = logs[0];
        if ((Logs.Count > 0 ? Logs[0].Info.Path : null) != newest.Path)
        {
            LoadLogs();
            SelectedLog = Logs.Count > 0 ? Logs[0] : null;
        }

        if (SelectedLog?.Info.Path != newest.Path)
        {
            IsLogLive = false;
            return;
        }

        IsLogLive = true;
        var length = new FileInfo(newest.Path).Length;
        if (length != _liveLength)
        {
            _liveLength = length;
            LogContent = ReadTail(newest.Path);
            ShowFindings(LaunchLogAnalyzer.Analyze(LogContent), IsDebugLog(LogContent));
        }
    }

    /// <summary>The log of a debug launch already has the details another one would add.</summary>
    private static bool IsDebugLog(string log) => log.Contains("\nDebug:     debug launch", StringComparison.Ordinal);

    private void ShowFindings(IReadOnlyList<LaunchFinding> findings, bool isDebug)
    {
        _lastGoodRow = null;
        Findings.Clear();
        foreach (var finding in findings)
        {
            Findings.Add(new FindingRow(Localizer.Instance.Format(finding.Message), finding.Evidence, finding.IsCrash, [.. ActionsFor(finding, isDebug)]));
        }

        OnPropertyChanged(nameof(HasFindings));
    }

    private FindingRow? _lastGoodRow;

    /// <summary>The runners of the selected log, when it is of a failure, and of the last session that ran well.</summary>
    private (RunnerSession Failed, RunnerSession Good)? _comparison;

    private (RunnerSession Failed, RunnerSession Good)? CompareRunners(LaunchLogInfo log, IReadOnlyList<LaunchFinding> findings) =>
        Runtime is { IsTranslated: true }
        // The folder's name is the reason with every runner.
        && findings.All(f => f.Kind != LaunchFindingKind.PathCharacters)
        && findings.Any(f => f.IsCrash || f.ExplainsExit || f.Kind == LaunchFindingKind.QuickExit)
        && RunnerHistory.Read(log) is { RanWell: false } failed
        && RunnerHistory.LastGood(_logs.List(Item.Id)) is { } good && !good.IsSameRunner(failed)
            ? (failed, good)
            : null;

    /// <summary>A failed launch used another runner than the last good one: the way back, above the other findings.</summary>
    private void ShowLastGoodRunner()
    {
        if (_lastGoodRow is not null)
        {
            Findings.Remove(_lastGoodRow);
            _lastGoodRow = null;
        }

        if (_comparison is var (failed, good) && Runtime is { CurrentRunner: { } current } runtime
            && good.FindInstalled(runtime.InstalledRunners) is var installed && installed?.Id != current.Id)
        {
            var message = Format.Text(
                "Launch.Finding.LastRunner",
                ("date", Format.DateTime(good.StartedAt)),
                ("duration", Format.Duration(good.Played)),
                ("runner", Name(good)),
                ("failed", Name(failed)));
            FindingAction action;
            if (installed is not { } runner)
            {
                message += Environment.NewLine + Format.Text("Launch.Finding.LastRunner.Gone", ("runner", good.Build));
                action = new FindingAction(Localizer.Instance["Launch.Fix.Download"], new RelayCommand(_actions.ShowRunnerDownloads));
            }
            else
            {
                action = new FindingAction(
                    Format.Text("Launch.Fix.LastRunner", ("runner", runner.DisplayName)),
                    new RelayCommand(() => runtime.SwitchRunnerAsync(runner, () => _actions.LaunchAsync(Item, null).Forget()).Forget()));
            }

            _lastGoodRow = new FindingRow(message, null, false, [action]);
            Findings.Insert(0, _lastGoodRow);
        }

        OnPropertyChanged(nameof(HasFindings));

        static string Name(RunnerSession session) =>
            Format.Parenthetical(session.RunnerName, session.Build == session.RunnerName ? null : session.Build);
    }

    /// <summary>
    /// The usual remedies for a finding. They lead to the
    /// setting or install a component into the prefix; nothing touches the game's files.
    /// </summary>
    private IEnumerable<FindingAction> ActionsFor(LaunchFinding finding, bool isDebug)
    {
        if (finding.File is { } file)
        {
            yield return Action("Launch.Fix.OpenFolder", () => UiShell.OpenFolder(Path.GetDirectoryName(file)!));
            yield break;
        }

        if (Item.IsTranslated && Runtime is { } runtime)
        {
            if (finding.Verb is { } verb)
            {
                yield return new FindingAction(Format.Text("Launch.Fix.Verb", ("verb", verb)), new RelayCommand(() =>
                {
                    if (runtime.InstallVerb(verb))
                    {
                        _shell.Info(Format.Text("Launch.Fix.Verb.Queued", ("verb", verb)));
                    }
                }));
            }

            if (finding.Kind == LaunchFindingKind.PathCharacters)
            {
                yield return Action("Launch.Fix.AsciiPath", () => _actions.UseAsciiPathAsync(Item.Id).Forget());
                yield break;
            }

            if (finding.Kind == LaunchFindingKind.LocaleMissing)
            {
                yield return Action("Launch.Fix.Locale", ShowRuntime);
                yield break;
            }

            if (finding.IsCrash || finding.ExplainsExit || finding.Kind is LaunchFindingKind.QuickExit or LaunchFindingKind.VideoPlayback)
            {
                yield return Action("Launch.Fix.Runner", ShowRuntime);
            }

            if (!isDebug && (finding.Kind is LaunchFindingKind.Signal or LaunchFindingKind.EarlyExit or LaunchFindingKind.QuickExit or LaunchFindingKind.WineCrash))
            {
                yield return new FindingAction(Localizer.Instance["Launch.Debug"], DebugLaunchCommand);
            }
        }

        if (HasLaunchSettings && (finding.Kind is LaunchFindingKind.EarlyExit or LaunchFindingKind.QuickExit))
        {
            yield return Action("Launch.Fix.Settings", ShowLaunchSettings);
        }

        static FindingAction Action(string label, Action run) => new(Localizer.Instance[label], new RelayCommand(run));
    }

    /// <summary>The underlying game was saved (here or elsewhere): refresh read-only facts.</summary>
    public void OnGameChanged(Game game)
    {
        if (game.Id != Item.Id)
        {
            return;
        }

        Runtime?.Update(game);
        if (game.InstallDirectory != _profilesDirectory)
        {
            LoadProfiles(game);
            OnPropertyChanged(nameof(InstallDirectory));
        }

        OnPropertyChanged(nameof(IsFolderMissing));
        foreach (var profile in Profiles)
        {
            profile.Inherited = InheritedOptions(game);
        }

        if (!IsInfoDirty)
        {
            LoadInfo(game);
        }

        OnPropertyChanged(nameof(LastPlayedText));
        OnPropertyChanged(nameof(IsInfoDirty));
        OnPropertyChanged(nameof(SteamPlaytimeText));
        OnPropertyChanged(nameof(VintnerPlaytimeText));
        foreach (var name in new[]
                 {
                     nameof(ReleaseDateText), nameof(ReleaseYearText), nameof(DevelopersText), nameof(PublishersText), nameof(Tags), nameof(HasLockedFields),
                     nameof(LockedFieldsText), nameof(IsPendingMatch), nameof(IsNotFound), nameof(DescriptionText),
                     nameof(HasDescription), nameof(IsDescriptionLong), nameof(NotesText), nameof(HasNotes), nameof(HasTags),
                 })
        {
            OnPropertyChanged(name);
        }

        LoadSessionsAsync().Forget();
        LoadMetadataAsync().Forget();
        LoadLogs();
    }

    partial void OnSelectedStatusChanged(OptionItem? value)
    {
        if (value?.Value is PlayStatus status && status != Item.Game.Status)
        {
            SaveAsync(g => g.Status = status).Forget();
        }
    }

    /// <summary>The rating as a choice: "not rated" or 1 to 10.</summary>
    public IReadOnlyList<OptionItem> RatingOptions { get; } =
        [OptionItem.Localized(0, "Detail.Rating.None"), .. Enumerable.Range(1, 10).Select(i => OptionItem.Fixed(i, i.ToString(System.Globalization.CultureInfo.CurrentCulture)))];

    public OptionItem SelectedRating
    {
        get => RatingOptions[Rating is { } r ? (int)Math.Clamp(r, 0, 10) : 0];
        set => Rating = value?.Value is int i and > 0 ? i : null;
    }

    partial void OnRatingChanged(decimal? value)
    {
        OnPropertyChanged(nameof(SelectedRating));
        var rating = value is null ? (int?)null : (int)Math.Clamp(value.Value, 0, 10);
        if (rating != Item.Game.Rating)
        {
            SaveAsync(g => g.Rating = rating).Forget();
        }
    }

    partial void OnSelectedLogChanged(LogRow? value)
    {
        _liveLength = -1;
        LogContent = value is null ? string.Empty : ReadTail(value.Info.Path);
        IReadOnlyList<LaunchFinding> findings = [];
        var isDebug = false;
        if (value is not null)
        {
            try
            {
                var log = LaunchLogStore.ReadForAnalysis(value.Info.Path);
                findings = LaunchLogAnalyzer.Analyze(log);
                isDebug = IsDebugLog(log);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The content shows the error.
            }
        }

        ShowFindings(findings, isDebug);
        _comparison = value is null ? null : CompareRunners(value.Info, findings);
        ShowLastGoodRunner();
    }

    [RelayCommand]
    private async Task SaveInfo()
    {
        if (string.IsNullOrWhiteSpace(EditTitle))
        {
            return;
        }

        await SaveAsync(g =>
        {
            void Set<T>(string field, T current, T edited, Action<T> assign)
            {
                if (!EqualityComparer<T>.Default.Equals(current, edited))
                {
                    assign(edited);
                    g.Lock(field); // user edits win over metadata refreshes
                }
            }

            Set(MetadataFields.Title, g.Title, EditTitle.Trim(), v => g.Title = v);
            Set(MetadataFields.OriginalTitle, g.OriginalTitle, Normalize(EditOriginalTitle), v => g.OriginalTitle = v);
            Set(MetadataFields.Description, g.Description, Normalize(EditDescription), v => g.Description = v);
            Set(MetadataFields.ReleaseDate, g.ReleaseDate, Normalize(EditReleaseDate), v => g.ReleaseDate = v);
            Set(MetadataFields.Developers, string.Join(", ", g.Developers), Normalize(EditDevelopers) ?? string.Empty, v => g.Developers = SplitList(v));
            Set(MetadataFields.Tags, string.Join(", ", g.Tags), Normalize(EditTags) ?? string.Empty, v => g.Tags = SplitList(v));
            g.SortTitle = Normalize(EditSortTitle);
            g.Notes = Normalize(EditNotes);
        });
        IsEditingInfo = false;
        _shell.Success(Localizer.Instance["Common.Saved"]);
    }

    [RelayCommand]
    private void Back()
    {
        Runtime?.Detach();
        Saves.Detach();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ResetInfo()
    {
        LoadInfo(Item.Game);
        IsEditingInfo = false;
    }

    [RelayCommand]
    private void AddProfile()
    {
        var profile = new LaunchProfile { GameId = Item.Id, Name = Localizer.Instance["Profile.Add"], SortOrder = Profiles.Count };
        var editor = new ProfileEditorViewModel(profile, Item.Game.InstallDirectory, _shell) { Inherited = InheritedOptions(Item.Game) };
        Profiles.Add(editor);
        SelectedProfile = editor;
    }

    private bool CanEditSelectedProfile() => SelectedProfile is not null;

    [RelayCommand(CanExecute = nameof(CanEditSelectedProfile))]
    private void DeleteProfile()
    {
        if (SelectedProfile is null || Profiles.Count <= 1)
        {
            return;
        }

        var wasDefault = SelectedProfile.IsDefault;
        Profiles.Remove(SelectedProfile);
        if (wasDefault)
        {
            Profiles[0].IsDefault = true;
        }

        SelectedProfile = Profiles.FirstOrDefault();
    }

    [RelayCommand(CanExecute = nameof(CanEditSelectedProfile))]
    private void SetDefaultProfile()
    {
        foreach (var profile in Profiles)
        {
            profile.IsDefault = profile == SelectedProfile;
        }
    }

    [RelayCommand]
    private async Task SaveProfiles() => await SaveProfilesAsync(onlyChanges: false);

    /// <summary>What was changed on the launch settings tab is saved before it is used. False: it cannot be, and the tab says why.</summary>
    private async Task<bool> SaveChangedProfilesAsync()
    {
        if (await SaveProfilesAsync(onlyChanges: true))
        {
            return true;
        }

        ShowLaunchSettings();
        return false;
    }

    private async Task<bool> SaveProfilesAsync(bool onlyChanges)
    {
        ProfileError = null;
        var profiles = new List<LaunchProfile>();
        for (var i = 0; i < Profiles.Count; i++)
        {
            if (!Profiles[i].TryBuild(i, out var profile, out var error))
            {
                SelectedProfile = Profiles[i];
                ProfileError = error;
                return false;
            }

            profiles.Add(profile);
        }

        if (onlyChanges && Texts(Profiles).SequenceEqual(_savedProfiles))
        {
            return true;
        }

        await SaveAsync(g => g.LaunchProfiles = profiles);
        _savedProfiles = Texts(Profiles);
        _shell.Success(Localizer.Instance["Common.Saved"]);
        return true;
    }

    /// <summary>The fields as they were loaded or last saved.</summary>
    private IReadOnlyList<object> _savedProfiles = [];

    private static IReadOnlyList<object> Texts(IEnumerable<ProfileEditorViewModel> profiles) =>
        [.. profiles.Select(p => (p.Id, p.Name, p.IsDefault, p.Executable, p.Arguments ?? "", p.WorkingDirectory ?? "", p.CommandTemplate ?? "", p.EnvironmentText ?? ""))];

    /// <summary>The button in the hero.</summary>
    [RelayCommand]
    private async Task Launch()
    {
        if (await SaveChangedProfilesAsync())
        {
            await _actions.LaunchAsync(Item, null);
        }
    }

    [RelayCommand]
    private async Task LaunchProfile(ProfileEditorViewModel? profile)
    {
        if (profile is not null && await SaveChangedProfilesAsync())
        {
            await _actions.LaunchAsync(Item, profile.Id);
        }
    }

    [RelayCommand]
    private async Task Preview()
    {
        var game = await _library.GetAsync(Item.Id);
        var profile = game?.LaunchProfiles.FirstOrDefault(p => p.Id == SelectedProfile?.Id) ?? game?.DefaultProfile;
        if (game is null || profile is null)
        {
            return;
        }

        try
        {
            var plan = await _sessions.BuildPlanAsync(game, profile);
            _shell.ShowDialog(dialog => new LaunchPreviewDialogViewModel(dialog, plan));
        }
        catch (LaunchException ex)
        {
            _shell.Error(LocalizableText.Of("Launch.Error.Title"), ex.UserMessage);
        }
    }

    [RelayCommand]
    private void OpenLogFolder() => UiShell.OpenFolder(_logs.DirectoryFor(Item.Id));

    [RelayCommand]
    private void RefreshLogs() => LoadLogs();

    [RelayCommand]
    private async Task DebugLaunch()
    {
        if (await SaveChangedProfilesAsync())
        {
            await _actions.LaunchAsync(Item.Id, null, debug: true);
        }
    }

    [RelayCommand]
    private Task CopyLog() => UiShell.CopyAsync(SelectedLog is null ? LogContent : ReadTail(SelectedLog.Info.Path, 8 << 20));

    private void LoadEditors(Game game)
    {
        LoadInfo(game);
        LoadProfiles(game);
    }

    /// <summary>The folder the paths in the launch items are relative to.</summary>
    private string? _profilesDirectory;

    private void LoadProfiles(Game game)
    {
        _profilesDirectory = game.InstallDirectory;
        Profiles.Clear();
        foreach (var profile in game.LaunchProfiles.OrderBy(p => p.SortOrder))
        {
            Profiles.Add(new ProfileEditorViewModel(profile, game.InstallDirectory, _shell) { Inherited = InheritedOptions(game) });
        }

        SelectedProfile = Profiles.FirstOrDefault(p => p.IsDefault) ?? Profiles.FirstOrDefault();
        _savedProfiles = Texts(Profiles);
    }

    /// <summary>The launch options a launch item without its own uses.</summary>
    private (string Line, bool IsGlobal)? InheritedOptions(Game game) =>
        !string.IsNullOrWhiteSpace(game.Settings.CommandTemplate) ? (game.Settings.CommandTemplate, false)
        : _settings?.Current.Launch.CommandTemplate is { } global && !string.IsNullOrWhiteSpace(global) ? (global, true)
        : null;

    private void LoadInfo(Game game)
    {
        EditTitle = game.Title;
        EditSortTitle = game.SortTitle;
        EditNotes = game.Notes;
        EditDescription = game.Description;
        EditOriginalTitle = game.OriginalTitle;
        EditReleaseDate = game.ReleaseDate;
        EditDevelopers = string.Join(", ", game.Developers);
        EditTags = string.Join(", ", game.Tags);
        SelectedStatus = Statuses.First(s => (PlayStatus)s.Value == game.Status);
        Rating = game.Rating;
    }

    [RelayCommand]
    private void AddSession() => _shell.ShowDialog(dialog => new SessionDialogViewModel(dialog, Item.Id, null, DateTimeOffset.Now, SaveSessionAsync));

    [RelayCommand]
    private void EditSession(SessionRow row) =>
        _shell.ShowDialog(dialog => new SessionDialogViewModel(dialog, Item.Id, row.Session, DateTimeOffset.Now, SaveSessionAsync));

    [RelayCommand]
    private void DeleteSession(SessionRow row) => _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
        dialog,
        Localizer.Instance["Session.Delete.Title"],
        Format.Text("Session.Delete.Message", ("started", row.Started), ("duration", row.Duration)),
        Localizer.Instance["Common.Delete"],
        async _ =>
        {
            await _sessionRepository.DeleteAsync(row.Session.Id);
            await _library.RefreshAsync(Item.Id);
        }));

    private async Task SaveSessionAsync(PlaySession session)
    {
        await _sessionRepository.ReviseAsync(session);
        await _library.RefreshAsync(Item.Id);
    }

    private async Task LoadSessionsAsync()
    {
        var sessions = await _sessionRepository.GetForGameAsync(Item.Id);
        var rows = new List<SessionRow>();
        foreach (var session in sessions.Where(s => s.State != SessionState.Running))
        {
            var note = session switch
            {
                { Source: SessionSource.SteamDelta } => Localizer.Instance["Detail.Sessions.SteamDelta"],
                { Source: SessionSource.Manual } => Localizer.Instance["Detail.Sessions.Manual"],
                { State: SessionState.Recovered } => Localizer.Instance["Detail.Sessions.Recovered"],
                _ => string.Empty,
            };
            rows.Add(new SessionRow(session, Format.DateTime(session.StartedAt), Format.Duration(session.DurationSeconds), note));
        }

        Sessions.Load(rows, r => r.Session.Id);
        RecentSessions = rows.Take(3).ToList();
        SessionCount = Sessions.Count;
        OnPropertyChanged(nameof(HasSessions));

        if (_statistics is not null && HasSessions)
        {
            var report = await _statistics.GetGameReportAsync(Item.Game);
            var culture = Localizer.Instance.Culture;
            PlayFacts =
            [
                new StatFact(Localizer.Instance["Detail.Stats.Average"], Format.Duration(report.AverageSessionSeconds)),
                new StatFact(Localizer.Instance["Stats.LongestSession"], Format.Duration(report.LongestSessionSeconds)),
                new StatFact(Localizer.Instance["Stats.PlayDays"], report.PlayDays.ToString("N0", culture)),
                new StatFact(Localizer.Instance["Detail.Stats.FirstPlayed"], report.FirstPlayed is { } first ? Format.DateTime(first) : "—"),
            ];
            PlaytimePoints = report.Cumulative
                .Select(p => new Controls.Charts.LinePoint(p.Day.DayNumber, p.Seconds, p.Day.ToString("d", culture)))
                .ToList();
        }
    }

    private void LoadLogs()
    {
        var selected = SelectedLog?.Info.Path;
        Logs.Clear();
        foreach (var log in _logs.List(Item.Id))
        {
            Logs.Add(new LogRow(log, Format.DateTimeSeconds(log.CreatedAt)));
        }

        SelectedLog = Logs.FirstOrDefault(l => l.Info.Path == selected) ?? Logs.FirstOrDefault();
        OnPropertyChanged(nameof(HasLogs));
    }

    private async Task SaveAsync(Action<Game> change)
    {
        var game = await _library.GetAsync(Item.Id);
        if (game is null)
        {
            return;
        }

        change(game);
        await _library.UpdateAsync(game);
    }

    private static string ReadTail(string path, int maxBytes = 256 * 1024)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maxBytes)
            {
                stream.Seek(-maxBytes, SeekOrigin.End);
            }

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException ex)
        {
            return ex.Message;
        }
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> SplitList(string value) =>
        value.Split([',', '，', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
}
