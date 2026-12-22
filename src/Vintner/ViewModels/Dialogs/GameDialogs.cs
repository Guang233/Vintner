using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Detection;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Localization;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>Confirmation shown when adding a game needs user input (docs/06-ui-design.md §4.6).</summary>
public sealed partial class AddGameDialogViewModel : ViewModelBase
{
    private readonly IDialog _dialog;
    private readonly DetectionResult _detection;
    private readonly Func<AddGameRequest, Task> _confirm;
    private readonly Action<string>? _runInstaller;

    public AddGameDialogViewModel(IDialog dialog, DetectionResult detection, Func<AddGameRequest, Task> confirm, Action<string>? runInstaller = null)
    {
        _dialog = dialog;
        _runInstaller = runInstaller;
        _detection = detection;
        _confirm = confirm;
        Title = detection.SuggestedTitle;
        Candidates = detection.Candidates
            .Where(c => c.Role != CandidateRole.Excluded)
            .Select(c => new CandidateItem(c, Path.GetRelativePath(detection.InstallDirectory, c.Path)))
            .ToList();
        if (Candidates.Count == 0 && detection.MainExecutable is { } main)
        {
            Candidates = [new CandidateItem(new ExecutableCandidate(main, ExecutableInspector.Inspect(main), 0, CandidateRole.Main), Path.GetFileName(main))];
        }

        SelectedCandidate = Candidates.FirstOrDefault(c => c.Candidate.Path == detection.MainExecutable) ?? (Candidates.Count > 0 ? Candidates[0] : null);
    }

    public sealed record CandidateItem(ExecutableCandidate Candidate, string Display);

    public IReadOnlyList<CandidateItem> Candidates { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KindText), nameof(IsTranslated), nameof(ExtraProfilesText), nameof(HasExtraProfiles))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial CandidateItem? SelectedCandidate { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string Title { get; set; }

    public string InstallDirectory => _detection.InstallDirectory;

    public bool IsTranslated => Kind == GameKind.Translated;

    public string KindText => Localizer.Instance[$"Game.Kind.{Kind}"];

    public bool ShowInstallerWarning => _detection.LooksLikeInstaller;

    public bool HasExtraProfiles => ExtraProfiles.Count > 0;

    public string ExtraProfilesText => Format.Text("Add.ExtraProfiles", ("names", string.Join(", ", ExtraProfiles.Select(Path.GetFileName))));

    private GameKind Kind => SelectedCandidate is null
        ? _detection.Kind
        : GameDetector.KindFor(SelectedCandidate.Candidate.Info, OperatingSystem.IsWindows());

    private List<string> ExtraProfiles =>
        _detection.ConfigurationTools.Where(t => t != SelectedCandidate?.Candidate.Path).ToList();

    private bool CanConfirm() => SelectedCandidate is not null && !string.IsNullOrWhiteSpace(Title);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task Confirm()
    {
        _dialog.Dismiss();
        await _confirm(new AddGameRequest
        {
            Title = Title,
            Kind = Kind,
            InstallDirectory = _detection.InstallDirectory,
            MainExecutable = SelectedCandidate!.Candidate.Path,
            AdditionalExecutables = ExtraProfiles,
        });
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();

    public bool CanRunInstaller => _runInstaller is not null && ShowInstallerWarning;

    /// <summary>The selected program is an installer: run it instead of adding it.</summary>
    [RelayCommand]
    private void RunInstaller()
    {
        if (SelectedCandidate is { } candidate && _runInstaller is not null)
        {
            _dialog.Dismiss();
            _runInstaller(candidate.Candidate.Path);
        }
    }
}

public sealed partial class RemoveGameDialogViewModel(IDialog dialog, Game game, bool hasPrefix, string? saveBackups, Func<bool, bool, Task> confirm) : ViewModelBase
{
    /// <summary>Save backups stay when the game goes; this says where.</summary>
    public string? SaveBackupsText { get; } = saveBackups is null ? null : Format.Text("Remove.SaveBackups", ("path", saveBackups));

    public bool HasSaveBackups => SaveBackupsText is not null;

    /// <summary>The game has a dedicated Wine prefix that may contain save data.</summary>
    public bool HasPrefix { get; } = hasPrefix;

    [ObservableProperty]
    public partial bool DeletePrefix { get; set; }

    public string Heading => Format.Text("Remove.Title", ("title", game.Title));

    public bool CanDeleteFiles { get; } = LibraryService.IsSafeToDelete(game.InstallDirectory) && Directory.Exists(game.InstallDirectory);

    public bool CannotDeleteFiles => !CanDeleteFiles;

    public string DeleteWarning => Format.Text("Remove.DeleteFilesWarning", ("path", game.InstallDirectory));

    [ObservableProperty]
    public partial bool DeleteFiles { get; set; }

    [RelayCommand]
    private async Task Confirm()
    {
        dialog.Dismiss();
        await confirm(DeleteFiles && CanDeleteFiles, DeletePrefix && HasPrefix);
    }

    [RelayCommand]
    private void Cancel() => dialog.Dismiss();
}

/// <summary>Shows the final command and environment without launching (FR-CFG-06).</summary>
public sealed partial class LaunchPreviewDialogViewModel(IDialog dialog, LaunchPlan plan) : ViewModelBase
{
    public string Command { get; } = ShellWords.Join(plan.Command);

    public string WorkingDirectory { get; } = plan.WorkingDirectory;

    public string Environment { get; } = string.Join(
        '\n',
        plan.EnvironmentSet.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}={kv.Value}    # {plan.Sources.GetValueOrDefault(LaunchSettingsResolver.EnvironmentKey(kv.Key))}")
            .Concat(plan.EnvironmentRemove.Order(StringComparer.Ordinal).Select(n => $"-{n}")));

    public bool HasEnvironment => Environment.Length > 0;

    [RelayCommand]
    private void Close() => dialog.Dismiss();
}
