using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Saves;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Library;

/// <summary>A save location, confirmed or offered.</summary>
public sealed partial class SaveLocationViewModel(SaveLocationState state, GameSavesViewModel page) : ViewModelBase
{
    public SaveLocation Location => state.Location;

    public bool IsRegistry => Location.Root == SaveRoot.Registry;

    public bool IsFolder => !IsRegistry;

    /// <summary>The path below its root; a pattern such as <c>save*.dat</c> stands for the files it matches.</summary>
    public string Name
    {
        get
        {
            if (IsRegistry)
            {
                return Location.Path;
            }

            var path = Location.Pattern is null ? Location.Path : Location.Path.Length == 0 ? Location.Pattern : $"{Location.Path}/{Location.Pattern}";
            return path.Length == 0 ? "/" : path;
        }
    }

    public string RootText => Localizer.Instance[$"Saves.Root.{Location.Root}"];

    public string Detail => state.Files == 0
        ? Localizer.Instance[IsRegistry ? "Saves.Registry.Empty" : "Saves.Location.Empty"]
        : IsRegistry ? Format.Text("Saves.Registry.Contents", ("count", state.Files))
        : Format.Text("Saves.Location.Contents", ("count", state.Files), ("size", Format.Size(state.Bytes)));

    public string? HostPath => IsRegistry ? SaveRegistry.Hive + Location.Path : state.HostPath;

    /// <summary>Only configuration files, or too large for saves.</summary>
    public bool IsDoubtful => !state.Recommended;

    [RelayCommand]
    private void OpenFolder()
    {
        if (Directory.Exists(state.HostPath))
        {
            UiShell.OpenFolder(state.HostPath);
        }
    }

    [RelayCommand]
    private Task Confirm() => page.ConfirmAsync(this);

    [RelayCommand]
    private Task Ignore() => page.IgnoreAsync(this);

    [RelayCommand]
    private Task Remove() => page.RemoveAsync(this);
}

public sealed partial class SaveBackupViewModel(SaveBackup backup, GameSavesViewModel page) : ViewModelBase
{
    public SaveBackup Backup { get; } = backup;

    public string Created => Format.DateTime(Backup.Info.CreatedAt);

    public string Detail => Format.Text("Saves.Location.Contents", ("count", Backup.Info.Files), ("size", Format.Size(Backup.Bytes)));

    public string TriggerText => Localizer.Instance[$"Saves.Trigger.{Backup.Info.Trigger}"];

    [RelayCommand]
    private void Restore() => page.ConfirmRestore(this);

    [RelayCommand]
    private void Delete() => page.ConfirmDelete(this);
}

/// <summary>The "saves" tab of a game (docs/modules/10-saves.md).</summary>
public sealed partial class GameSavesViewModel : ViewModelBase
{
    private readonly GameItemViewModel _item;
    private readonly SaveBackupService _saves;
    private readonly UiShell _shell;

    public GameSavesViewModel(GameItemViewModel item, SaveBackupService saves, UiShell shell)
    {
        ArgumentNullException.ThrowIfNull(saves);
        _item = item;
        _saves = saves;
        _shell = shell;
        _saves.Changed += OnChanged;
        LoadAsync().Forget();
    }

    public ObservableCollection<SaveLocationViewModel> Locations { get; } = [];

    public ObservableCollection<SaveLocationViewModel> Candidates { get; } = [];

    public ObservableCollection<SaveBackupViewModel> Backups { get; } = [];

    public bool HasLocations => Locations.Count > 0;

    public bool HasCandidates => Candidates.Count > 0;

    public bool HasBackups => Backups.Count > 0;

    /// <summary>Nothing found and nothing added yet.</summary>
    public bool IsEmpty => !HasLocations && !HasCandidates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    public bool IsIdle => !IsBusy;

    public void Detach() => _saves.Changed -= OnChanged;

    private void OnChanged(object? sender, Guid gameId)
    {
        if (gameId == _item.Id)
        {
            Dispatcher.UIThread.Post(() => LoadAsync().Forget());
        }
    }

    private async Task LoadAsync()
    {
        var state = await _saves.GetAsync(_item.Id);
        Fill(Locations, state.Locations.Select(l => new SaveLocationViewModel(l, this)));
        Fill(Candidates, state.Candidates.Select(l => new SaveLocationViewModel(l, this)));
        Fill(Backups, state.Backups.Select(b => new SaveBackupViewModel(b, this)));
        OnPropertyChanged(nameof(HasLocations));
        OnPropertyChanged(nameof(HasCandidates));
        OnPropertyChanged(nameof(HasBackups));
        OnPropertyChanged(nameof(IsEmpty));

        static void Fill<T>(ObservableCollection<T> list, IEnumerable<T> items)
        {
            list.Clear();
            foreach (var item in items)
            {
                list.Add(item);
            }
        }
    }

    [RelayCommand]
    private Task Detect() => RunAsync(async () =>
    {
        if (!await _saves.DetectAsync(_item.Id))
        {
            _shell.Info(Localizer.Instance["Saves.Detect.NeverPlayed"]);
        }
        else if ((await _saves.GetAsync(_item.Id)).Candidates.Count == 0)
        {
            _shell.Info(Localizer.Instance["Saves.Detect.None"]);
        }
    });

    [RelayCommand]
    private async Task AddFolder()
    {
        if (await UiShell.PickFolderAsync("Saves.AddFolder.Picker") is { } folder)
        {
            await RunAsync(() => _saves.AddFolderAsync(_item.Id, folder));
        }
    }

    /// <summary>There is a registry to look into.</summary>
    public bool CanAddRegistryKey => OperatingSystem.IsLinux() && _item.Game.Kind == Core.Games.GameKind.Translated;

    [RelayCommand]
    private async Task AddRegistryKey()
    {
        var keys = await _saves.RegistryKeysAsync(_item.Id);
        _shell.ShowDialog(dialog => new RegistryKeyDialogViewModel(dialog, keys, key => RunAsync(() => _saves.AddRegistryKeyAsync(_item.Id, key))));
    }

    [RelayCommand]
    private Task BackUp() => RunAsync(async () =>
    {
        _shell.Info(await _saves.BackupAsync(_item.Id, SaveBackupTrigger.Manual) is null
            ? Localizer.Instance["Saves.BackUp.Unchanged"]
            : Localizer.Instance["Saves.BackUp.Done"]);
    });

    [RelayCommand]
    private async Task Import()
    {
        if (await UiShell.PickFileAsync("Saves.Import.Picker") is { } file)
        {
            await RunAsync(() => _saves.ImportAsync(_item.Id, file));
        }
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        var directory = _saves.DirectoryOf(_item.Id);
        Directory.CreateDirectory(directory);
        UiShell.OpenFolder(directory);
    }

    internal Task ConfirmAsync(SaveLocationViewModel item) => RunAsync(async () =>
    {
        await _saves.ConfirmAsync(_item.Id, item.Location);
        await _saves.BackupAsync(_item.Id, SaveBackupTrigger.Automatic);
    });

    internal Task IgnoreAsync(SaveLocationViewModel item) => RunAsync(() => _saves.IgnoreAsync(_item.Id, item.Location));

    internal Task RemoveAsync(SaveLocationViewModel item) => RunAsync(() => _saves.RemoveAsync(_item.Id, item.Location));

    internal void ConfirmRestore(SaveBackupViewModel item) => _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
        dialog,
        Format.Text("Saves.Restore.Title", ("date", item.Created)),
        Localizer.Instance["Saves.Restore.Message"],
        Localizer.Instance["Saves.Restore"],
        _ => RunAsync(async () =>
        {
            var result = await _saves.RestoreAsync(_item.Id, item.Backup);
            if (result.Skipped > 0)
            {
                _shell.Warning(
                    Format.Text("Saves.Restore.Done", ("count", result.Restored)),
                    Format.Text("Saves.Restore.Skipped", ("count", result.Skipped)));
            }
            else
            {
                _shell.Success(Format.Text("Saves.Restore.Done", ("count", result.Restored)));
            }
        }),
        isDanger: false));

    internal void ConfirmDelete(SaveBackupViewModel item) => _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
        dialog,
        Format.Text("Saves.Delete.Title", ("date", item.Created)),
        Localizer.Instance["Saves.Delete.Message"],
        Localizer.Instance["Common.Delete"],
        _ => RunAsync(() => _saves.DeleteAsync(_item.Id, item.Backup))));

    private async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is SaveException or Core.Runners.RunnerException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _shell.Error(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
