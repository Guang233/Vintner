using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Runtime;

namespace Vintner.ViewModels.Library;

public sealed record SessionRow(string Started, string Duration, string Note);

public sealed record LogRow(LaunchLogInfo Info, string Name);

/// <summary>Game detail page (docs/06-ui-design.md §4.2–4.4).</summary>
public sealed partial class GameDetailViewModel : ViewModelBase
{
    private readonly LibraryService _library;
    private readonly IPlaySessionRepository _sessionRepository;
    private readonly GameSessionService _sessions;
    private readonly LaunchLogStore _logs;
    private readonly GameActions _actions;
    private readonly UiShell _shell;

    public GameDetailViewModel(
        GameItemViewModel item,
        LibraryService library,
        IPlaySessionRepository sessionRepository,
        GameSessionService sessions,
        LaunchLogStore logs,
        GameActions actions,
        UiShell shell,
        IServiceProvider services)
    {
        Item = item;
        _library = library;
        _sessionRepository = sessionRepository;
        _sessions = sessions;
        _logs = logs;
        _actions = actions;
        _shell = shell;
        Statuses = Enum.GetValues<PlayStatus>().Select(s => OptionItem.Localized(s, $"Game.Status.{s}")).ToList();
        LoadEditors(item.Game);
        Runtime = OperatingSystem.IsLinux()
            ? Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<GameRuntimeViewModel>(services, item.Game)
            : null;
        _ = LoadSessionsAsync();
        LoadLogs();
    }

    public GameItemViewModel Item { get; }

    /// <summary>Runner, prefix, locale and wrappers (Linux only).</summary>
    public GameRuntimeViewModel? Runtime { get; }

    public bool HasRuntime => Runtime is not null;

    /// <summary>Raised when the user navigates back to the library.</summary>
    public event EventHandler? CloseRequested;

    public IReadOnlyList<OptionItem> Statuses { get; }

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
                                     || Normalize(EditNotes) != Item.Game.Notes || Normalize(EditDescription) != Item.Game.Description;

    public string InstallDirectory => Item.Game.InstallDirectory;

    public string AddedText => Format.DateTime(Item.Game.AddedAt);

    public string LastPlayedText => Item.Game.LastPlayedAt is { } last ? Format.DateTime(last) : "—";

    // ---- Sessions ----
    public ObservableCollection<SessionRow> Sessions { get; } = [];

    [ObservableProperty]
    public partial int SessionCount { get; set; }

    public bool HasSessions => Sessions.Count > 0;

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

    public void Tick() => Item.Tick();

    /// <summary>The underlying game was saved (here or elsewhere): refresh read-only facts.</summary>
    public void OnGameChanged(Game game)
    {
        if (game.Id != Item.Id)
        {
            return;
        }

        if (!IsInfoDirty)
        {
            LoadInfo(game);
        }

        OnPropertyChanged(nameof(LastPlayedText));
        OnPropertyChanged(nameof(IsInfoDirty));
        _ = LoadSessionsAsync();
        LoadLogs();
    }

    partial void OnSelectedStatusChanged(OptionItem? value)
    {
        if (value?.Value is PlayStatus status && status != Item.Game.Status)
        {
            _ = SaveAsync(g => g.Status = status);
        }
    }

    partial void OnRatingChanged(decimal? value)
    {
        var rating = value is null ? (int?)null : (int)Math.Clamp(value.Value, 0, 10);
        if (rating != Item.Game.Rating)
        {
            _ = SaveAsync(g => g.Rating = rating);
        }
    }

    partial void OnSelectedLogChanged(LogRow? value) => LogContent = value is null ? string.Empty : ReadTail(value.Info.Path);

    [RelayCommand]
    private async Task SaveInfo()
    {
        if (string.IsNullOrWhiteSpace(EditTitle))
        {
            return;
        }

        await SaveAsync(g =>
        {
            g.Title = EditTitle.Trim();
            g.SortTitle = Normalize(EditSortTitle);
            g.Notes = Normalize(EditNotes);
            g.Description = Normalize(EditDescription);
        });
        _shell.Success(Localizer.Instance["Common.Saved"]);
    }

    [RelayCommand]
    private void Back()
    {
        Runtime?.Detach();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ResetInfo() => LoadInfo(Item.Game);

    [RelayCommand]
    private void AddProfile()
    {
        var profile = new LaunchProfile { GameId = Item.Id, Name = Localizer.Instance["Profile.Add"], SortOrder = Profiles.Count };
        var editor = new ProfileEditorViewModel(profile, Item.Game.InstallDirectory, _shell);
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
    private async Task SaveProfiles()
    {
        ProfileError = null;
        var profiles = new List<LaunchProfile>();
        for (var i = 0; i < Profiles.Count; i++)
        {
            if (!Profiles[i].TryBuild(i, out var profile, out var error))
            {
                SelectedProfile = Profiles[i];
                ProfileError = error;
                return;
            }

            profiles.Add(profile);
        }

        await SaveAsync(g => g.LaunchProfiles = profiles);
        _shell.Success(Localizer.Instance["Common.Saved"]);
    }

    [RelayCommand]
    private async Task LaunchProfile(ProfileEditorViewModel? profile)
    {
        if (profile is not null)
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

    private void LoadEditors(Game game)
    {
        LoadInfo(game);
        Profiles.Clear();
        foreach (var profile in game.LaunchProfiles.OrderBy(p => p.SortOrder))
        {
            Profiles.Add(new ProfileEditorViewModel(profile, game.InstallDirectory, _shell));
        }

        SelectedProfile = Profiles.FirstOrDefault(p => p.IsDefault) ?? Profiles.FirstOrDefault();
    }

    private void LoadInfo(Game game)
    {
        EditTitle = game.Title;
        EditSortTitle = game.SortTitle;
        EditNotes = game.Notes;
        EditDescription = game.Description;
        SelectedStatus = Statuses.First(s => (PlayStatus)s.Value == game.Status);
        Rating = game.Rating;
    }

    private async Task LoadSessionsAsync()
    {
        var sessions = await _sessionRepository.GetForGameAsync(Item.Id);
        Sessions.Clear();
        foreach (var session in sessions.Where(s => s.State != SessionState.Running))
        {
            var note = session.State == SessionState.Recovered ? Localizer.Instance["Detail.Sessions.Recovered"] : string.Empty;
            Sessions.Add(new SessionRow(Format.DateTime(session.StartedAt), Format.Duration(session.DurationSeconds), note));
        }

        SessionCount = Sessions.Count;
        OnPropertyChanged(nameof(HasSessions));
    }

    private void LoadLogs()
    {
        var selected = SelectedLog?.Info.Path;
        Logs.Clear();
        foreach (var log in _logs.List(Item.Id))
        {
            Logs.Add(new LogRow(log, Path.GetFileNameWithoutExtension(log.Path)));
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
}
