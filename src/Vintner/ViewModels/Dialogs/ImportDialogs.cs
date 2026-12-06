using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SukiUI.Dialogs;
using Vintner.Core.Library;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Dialogs;

/// <summary>A path prefix to replace when importing on another machine.</summary>
public sealed partial class MappingRow(string from, Action<MappingRow> remove) : ViewModelBase
{
    [ObservableProperty]
    public partial string From { get; set; } = from;

    [ObservableProperty]
    public partial string To { get; set; } = string.Empty;

    [RelayCommand]
    private void Remove() => remove(this);

    [RelayCommand]
    private async Task Browse()
    {
        if (await UiShell.PickFolderAsync("Backup.Import.PickFolder") is { } folder)
        {
            To = folder;
        }
    }
}

/// <summary>Import of a library export (FR-LIB-11, docs/modules/01-library.md §7).</summary>
public sealed partial class ImportDialogViewModel : ViewModelBase
{
    private readonly ISukiDialog _dialog;
    private readonly string _archive;
    private readonly ILibraryArchive _archives;
    private readonly LibraryService _library;
    private readonly CollectionService _collections;
    private readonly UiShell _shell;

    public ImportDialogViewModel(
        ISukiDialog dialog, string archive, ImportPreview preview, ILibraryArchive archives, LibraryService library, CollectionService collections, UiShell shell)
    {
        _dialog = dialog;
        _archive = archive;
        _archives = archives;
        _library = library;
        _collections = collections;
        _shell = shell;
        Preview = preview;
        Conflicts = Enum.GetValues<ImportConflict>().Select(c => OptionItem.Localized(c, $"Backup.Conflict.{c}")).ToList();
        SelectedConflict = Conflicts[0];
        foreach (var prefix in preview.SuggestedPrefixes)
        {
            Mappings.Add(new MappingRow(prefix, Remove));
        }
    }

    public ImportPreview Preview { get; }

    public string SourceText => Format.Text("Backup.Import.Source",
        ("version", Preview.Manifest.AppVersion.Split('+')[0]),
        ("platform", Preview.Manifest.Platform),
        ("date", Format.DateTime(Preview.Manifest.ExportedAt)));

    public string ContentsText => Format.Text("Backup.Import.Contents",
        ("games", Preview.Manifest.Games), ("sessions", Preview.Manifest.Sessions), ("collections", Preview.Manifest.Collections));

    public bool HasConflicts => Preview.ConflictingGames > 0;

    public string ConflictText => Format.Text("Backup.Import.Conflicts", ("count", Preview.ConflictingGames));

    public IReadOnlyList<OptionItem> Conflicts { get; }

    [ObservableProperty]
    public partial OptionItem SelectedConflict { get; set; }

    public bool HasMissing => Preview.MissingDirectories > 0;

    public string MissingText => Format.Text("Backup.Import.Missing", ("count", Preview.MissingDirectories));

    public ObservableCollection<MappingRow> Mappings { get; } = [];

    public bool CanImportSettings => Preview.Manifest.HasSettings;

    [ObservableProperty]
    public partial bool ImportSettings { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    public partial bool IsImporting { get; set; }

    [RelayCommand]
    private void AddMapping() => Mappings.Add(new MappingRow(string.Empty, Remove));

    private bool CanImport() => !IsImporting;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task Import()
    {
        IsImporting = true;
        try
        {
            var options = new ImportOptions
            {
                Conflict = (ImportConflict)SelectedConflict.Value,
                Mappings = [.. Mappings.Where(m => m.From.Trim().Length > 0 && m.To.Trim().Length > 0).Select(m => new PathMapping(m.From.Trim(), m.To.Trim()))],
                ImportSettings = ImportSettings,
            };
            var result = await Task.Run(() => _archives.ImportAsync(_archive, options));
            _library.NotifyReloaded();
            _collections.NotifyChanged();
            _dialog.Dismiss();
            _shell.Success(Format.Text("Backup.Import.Done", ("added", result.Added), ("replaced", result.Replaced), ("skipped", result.Skipped)));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            _shell.Error(ex);
        }
        finally
        {
            IsImporting = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();

    private void Remove(MappingRow row) => Mappings.Remove(row);
}
