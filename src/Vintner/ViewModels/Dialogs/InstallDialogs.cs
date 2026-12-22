using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Installation;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Tasks;
using Vintner.Localization;
using Vintner.Services;
using Vintner.Services.Shell;
using Vintner.ViewModels.Tasks;

namespace Vintner.ViewModels.Dialogs;

public enum InstallPhase
{
    Setup,
    Running,
    Results,
}

/// <summary>A program found after installation.</summary>
public sealed class InstallCandidateRow(InstallCandidate candidate)
{
    public InstallCandidate Candidate { get; } = candidate;

    public string Title => Candidate.Title;

    public string Path => Candidate.Executable;

    public string SourceText => Localizer.Instance["Install.Source." + Candidate.Source];
}

/// <summary>Runs an installer and adds the installed game (docs/modules/04-installation.md §3).</summary>
public sealed partial class InstallDialogViewModel : ViewModelBase
{
    private static readonly Guid NewPrefix = Guid.Empty;

    private readonly IDialog _dialog;
    private readonly InstallFlow _flow;
    private readonly string _installer;
    private InstallSession? _session;
    private Prefix? _createdPrefix;
    private bool _aborted;

    public InstallDialogViewModel(IDialog dialog, InstallFlow flow, string installer, DiscInspection? disc = null)
    {
        _dialog = dialog;
        _flow = flow;
        _installer = installer;
        Programs = disc?.Installers ?? [];
        SelectedProgram = Programs.Count > 0 ? Programs[0] : null;

        // An image is named after the game; the folder it is in (Downloads) is not.
        Title = disc is null
            ? Core.Detection.GameTitleGuesser.Guess(installer, System.IO.Path.GetDirectoryName(installer) ?? installer)
            : Core.Detection.GameTitleGuesser.Clean(System.IO.Path.GetFileNameWithoutExtension(installer)) is { Length: > 0 } name ? name : disc.Label;
        HasPrefixes = flow.Prefixes is not null;
        Templates = [.. (flow.Templates?.All ?? PrefixTemplate.BuiltIn).Select(Runtime.TemplateText.Option)];
        var suggested = Title.Any(c => c > 0x2E80) || Core.Metadata.VisualNovelHints.Detect(disc is null ? System.IO.Path.GetDirectoryName(installer) ?? string.Empty : string.Empty, Title)
            ? (flow.Templates?.ForVisualNovel(Title, installer) ?? PrefixTemplate.SuggestGalgame(Title, installer)).Id
            : PrefixTemplate.DefaultId;
        SelectedTemplate = Templates.First(t => (string)t.Value == suggested);
        PrefixChoices = [OptionItem.Localized(NewPrefix, "Install.Prefix.New")];
        SelectedPrefix = PrefixChoices[0];
        LoadPrefixesAsync().Forget();
    }

    public string InstallerName => System.IO.Path.GetFileName(_installer);

    /// <summary>The programs of a disc that may be its installer.</summary>
    public IReadOnlyList<string> Programs { get; }

    [ObservableProperty]
    public partial string? SelectedProgram { get; set; }

    public bool IsDisc => Programs.Count > 0;

    public bool HasPrefixes { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(AddCommand))]
    public partial string Title { get; set; }

    public IReadOnlyList<OptionItem> Templates { get; }

    [ObservableProperty]
    public partial OptionItem SelectedTemplate { get; set; }

    [ObservableProperty]
    public partial List<OptionItem> PrefixChoices { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewPrefix))]
    public partial OptionItem SelectedPrefix { get; set; }

    public bool IsNewPrefix => SelectedPrefix.Value is Guid id && id == NewPrefix;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsRunning), nameof(IsResults))]
    public partial InstallPhase Phase { get; set; }

    public bool IsSetup => Phase == InstallPhase.Setup;

    public bool IsRunning => Phase == InstallPhase.Running;

    public bool IsResults => Phase == InstallPhase.Results;

    [ObservableProperty]
    public partial TaskItemViewModel? CurrentTask { get; set; }

    public ObservableCollection<InstallCandidateRow> Candidates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedPath))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial InstallCandidateRow? SelectedCandidate { get; set; }

    public string? SelectedPath => SelectedCandidate?.Path;

    public bool HasNoCandidates => IsResults && Candidates.Count == 0;

    private bool CanStart() => !string.IsNullOrWhiteSpace(Title);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task Start()
    {
        Phase = InstallPhase.Running;
        try
        {
            Prefix? prefix = null;
            if (_flow.Prefixes is { } prefixes)
            {
                if (IsNewPrefix)
                {
                    prefix = _createdPrefix = await prefixes.CreateForInstallAsync(Title.Trim());
                    if ((_flow.Templates?.Find(SelectedTemplate.Value as string) ?? PrefixTemplate.Find(SelectedTemplate.Value as string))
                        is { Id: not PrefixTemplate.DefaultId } template)
                    {
                        // The installer needs the locale (e.g. Japanese) and fonts too.
                        if (await Track(prefixes.ApplyTemplate(prefix, template)) == BackgroundTaskState.Failed)
                        {
                            _flow.Shell.Error(CurrentTask!.Task.Error!);
                        }
                    }
                }
                else
                {
                    prefix = await prefixes.GetAsync((Guid)SelectedPrefix.Value);
                }
            }

            if (_aborted)
            {
                return;
            }

            _session = _flow.Installer.Start(_installer, prefix, SelectedProgram);
            var state = await Track(_session.Task);
            if (state == BackgroundTaskState.Failed)
            {
                _flow.Shell.Error(_session.Task.Error!);
            }

            if (_aborted)
            {
                return;
            }

            foreach (var candidate in await _flow.Installer.AnalyzeAsync(_session))
            {
                Candidates.Add(new InstallCandidateRow(candidate));
            }

            SelectedCandidate = Candidates.FirstOrDefault();
            if (SelectedCandidate is { } best && best.Candidate.Source != InstallCandidateSource.NewDirectory)
            {
                Title = best.Title;
            }

            Phase = InstallPhase.Results;
            OnPropertyChanged(nameof(HasNoCandidates));
        }
        catch (Exception ex) when (ex is RunnerException or IOException or InvalidOperationException)
        {
            _flow.Shell.Error(ex);
            Phase = InstallPhase.Setup;
        }
    }

    /// <summary>The installer left something running: stop waiting and look at what was installed.</summary>
    [RelayCommand]
    private void Finished() => _session?.Task.Cancel();

    [RelayCommand]
    private async Task Browse()
    {
        var file = await UiShell.PickFileAsync("Install.PickExecutable");
        if (file is null)
        {
            return;
        }

        var row = new InstallCandidateRow(new InstallCandidate(
            file, null, Title, System.IO.Path.GetDirectoryName(file)!, InstallCandidateSource.NewDirectory, 0));
        Candidates.Insert(0, row);
        SelectedCandidate = row;
        OnPropertyChanged(nameof(HasNoCandidates));
    }

    private bool CanAdd() => SelectedCandidate is not null && !string.IsNullOrWhiteSpace(Title) && _session is not null;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task Add()
    {
        try
        {
            var game = await _flow.Installer.AddGameAsync(_session!, SelectedCandidate!.Candidate, Title.Trim());
            _dialog.Dismiss();
            _flow.OnGameAdded(game);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            _flow.Shell.Error(ex);
        }
    }

    [RelayCommand]
    private async Task Cancel()
    {
        _aborted = true;
        _dialog.Dismiss();
        CurrentTask?.Task.Cancel();
        if (_createdPrefix is { } prefix && _flow.Prefixes is { } prefixes && Phase != InstallPhase.Results)
        {
            // Nothing worth keeping was installed into the new prefix.
            try
            {
                if (CurrentTask is { } task)
                {
                    await task.Task.Completion;
                }

                await prefixes.KillAllAsync(prefix);
                await prefixes.DeleteAsync(prefix, deleteFiles: true);
            }
            catch (Exception ex) when (ex is RunnerException or IOException or UnauthorizedAccessException)
            {
                _flow.Shell.Error(ex);
            }
        }
    }

    partial void OnSelectedCandidateChanged(InstallCandidateRow? value)
    {
        if (value is not null && value.Candidate.Source != InstallCandidateSource.NewDirectory && Phase == InstallPhase.Results)
        {
            Title = value.Title;
        }
    }

    private async Task<BackgroundTaskState> Track(BackgroundTask task)
    {
        CurrentTask?.Detach();
        CurrentTask = new TaskItemViewModel(task);
        return await task.Completion;
    }

    private async Task LoadPrefixesAsync()
    {
        if (_flow.Prefixes is not { } prefixes)
        {
            return;
        }

        var shared = (await prefixes.GetAllAsync()).Where(p => p.IsShared).ToList();
        PrefixChoices =
        [
            OptionItem.Localized(NewPrefix, "Install.Prefix.New"),
            .. shared.Select(p => OptionItem.Fixed(p.Id, Format.Text("Runtime.Prefix.Shared", ("name", p.Name)))),
        ];
        SelectedPrefix = PrefixChoices[0];
    }
}

/// <summary>An encoding choice with its preview.</summary>
public sealed class EncodingOption(EncodingCandidate candidate)
{
    public EncodingCandidate Candidate { get; } = candidate;

    public string Label => Localizer.Instance["Encoding." + Candidate.Name];

    public override string ToString() => Label;
}

/// <summary>Extracts a game archive with the right file name encoding (docs/modules/04-installation.md §4).</summary>
public sealed partial class ArchiveDialogViewModel : ViewModelBase
{
    private readonly IDialog _dialog;
    private readonly InstallFlow _flow;
    private readonly string _archive;
    private readonly Func<string, Task> _extracted;
    private ArchiveInspection? _inspection;

    public ArchiveDialogViewModel(IDialog dialog, InstallFlow flow, string archive, Func<string, Task> extracted)
    {
        _dialog = dialog;
        _flow = flow;
        _archive = archive;
        _extracted = extracted;
        BaseDirectory = flow.GamesDirectory;
        DeleteArchive = flow.Settings.Current.Install.DeleteArchiveAfterExtract;
        InspectAsync().Forget();
    }

    public string ArchiveName => Path.GetFileName(_archive);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    [NotifyCanExecuteChangedFor(nameof(ExtractCommand))]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    [NotifyCanExecuteChangedFor(nameof(ExtractCommand))]
    public partial bool NeedsPassword { get; set; }

    [ObservableProperty]
    public partial string? Password { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    public bool IsReady => !IsLoading && !NeedsPassword && _inspection is not null;

    [ObservableProperty]
    public partial List<EncodingOption> Encodings { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Sample), nameof(GameDirectory))]
    public partial EncodingOption? SelectedEncoding { get; set; }

    [ObservableProperty]
    public partial bool ShowEncodings { get; set; }

    public IReadOnlyList<string> Sample => SelectedEncoding?.Candidate.Sample ?? [];

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameDirectory))]
    public partial string BaseDirectory { get; set; }

    [ObservableProperty]
    public partial bool DeleteArchive { get; set; }

    /// <summary>Where the game ends up: the archive's top folder, or a folder named after the archive.</summary>
    public string GameDirectory => Plan().GameDirectory;

    /// <summary>
    /// Archives with a single top folder are extracted into the base directory (into a numbered
    /// folder when that name is taken); others into a new folder named after the archive.
    /// </summary>
    private (string Destination, string GameDirectory) Plan()
    {
        var target = Path.Combine(BaseDirectory, FolderName);
        if (_inspection?.RootDirectory is null)
        {
            var unique = Unique(target);
            return (unique, unique);
        }

        if (Unique(target) == target)
        {
            return (BaseDirectory, target);
        }

        var container = Unique(target);
        return (container, Path.Combine(container, FolderName));
    }

    private string FolderName
    {
        get
        {
            if (_inspection?.RootDirectory is { } root)
            {
                return SelectedEncoding is { } e && _inspection.HasCodePageNames && root.All(c => c <= 0xFF)
                    ? FileNameEncoding.Get(e.Candidate.Name).GetString(Encoding.Latin1.GetBytes(root))
                    : root;
            }

            var name = Path.GetFileNameWithoutExtension(_archive);
            foreach (var suffix in new[] { ".part1", ".part01", ".7z", ".zip" })
            {
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^suffix.Length];
                }
            }

            return Core.Detection.GameTitleGuesser.Clean(name) is { Length: > 0 } clean ? clean : name;
        }
    }

    [RelayCommand]
    private Task Unlock() => InspectAsync();

    [RelayCommand]
    private async Task BrowseDestination()
    {
        if (await UiShell.PickFolderAsync("Archive.PickDestination") is { } folder)
        {
            BaseDirectory = folder;
        }
    }

    private bool CanExtract() => IsReady && SelectedEncoding is not null;

    [RelayCommand(CanExecute = nameof(CanExtract))]
    private void Extract()
    {
        var (destination, gameDirectory) = Plan();
        _dialog.Dismiss();
        _flow.Extract(_archive, destination, gameDirectory, SelectedEncoding!.Candidate.Name, Password, DeleteArchive, _extracted);
        _flow.Shell.Info(Format.Text("Archive.Extracting", ("name", ArchiveName)));
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();

    private async Task InspectAsync()
    {
        IsLoading = true;
        Error = null;
        try
        {
            var inspection = await _flow.Archives.InspectAsync(_archive, string.IsNullOrEmpty(Password) ? null : Password);
            NeedsPassword = inspection.NeedsPassword;
            if (inspection.NeedsPassword)
            {
                Error = string.IsNullOrEmpty(Password) ? null : Localizer.Instance["Archive.WrongPassword"];
                return;
            }

            _inspection = inspection;
            Encodings = inspection.Encodings.Select(e => new EncodingOption(e)).ToList();
            ShowEncodings = inspection.HasCodePageNames;
            SelectedEncoding = Encodings.FirstOrDefault();
            SummaryText = Format.Text("Archive.Summary", ("files", inspection.FileCount), ("size", Format.Size(inspection.TotalSize)));
        }
        catch (InvalidDataException ex)
        {
            Error = Format.Text("Archive.Invalid", ("detail", ex.Message));
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(GameDirectory));
            ExtractCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Keeps existing folders untouched by appending a number.</summary>
    private static string Unique(string path)
    {
        if (!Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any())
        {
            return path;
        }

        for (var i = 2; ; i++)
        {
            var candidate = $"{path} ({i})";
            if (!Directory.Exists(candidate))
            {
                return candidate;
            }
        }
    }
}
