using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Detection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Localization;
using Vintner.Services;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>A game found by the folder scan.</summary>
public sealed partial class ScannedGameRow(ScannedGame game, Action changed) : ViewModelBase
{
    public ScannedGame Game { get; } = game;

    public string Executable => Game.Detection.MainExecutable!;

    public string KindText => Localizer.Instance[$"Game.Kind.{Game.Detection.Kind}"];

    /// <summary>The main executable was a guess; worth checking.</summary>
    public bool NeedsLook => !Game.IsConfident;

    [ObservableProperty]
    public partial string Title { get; set; } = game.Detection.SuggestedTitle;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = game.IsConfident;

    partial void OnIsSelectedChanged(bool value) => changed();
}

/// <summary>Batch add (FR-LIB-05): scans a folder and adds the selected games.</summary>
public sealed partial class BatchAddDialogViewModel : ViewModelBase, IDisposable
{
    private readonly IDialog _dialog;
    private readonly LibraryService _library;
    private readonly UiShell _shell;
    private readonly CancellationTokenSource _cancel = new();

    public BatchAddDialogViewModel(IDialog dialog, string folder, LibraryService library, UiShell shell)
    {
        _dialog = dialog;
        _library = library;
        _shell = shell;
        Folder = folder;
        ScanAsync().Forget();
    }

    public string Folder { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone), nameof(HasNone))]
    public partial bool IsScanning { get; set; } = true;

    public bool IsDone => !IsScanning;

    [ObservableProperty]
    public partial string CurrentFolder { get; set; } = string.Empty;

    public ObservableCollection<ScannedGameRow> Rows { get; } = [];

    public bool HasNone => IsDone && Rows.Count == 0;

    public int SelectedCount => Rows.Count(r => r.IsSelected);

    public string AddText => Format.Text("BatchAdd.Add", ("count", SelectedCount));

    public string SummaryText => Format.Text("BatchAdd.Found", ("count", Rows.Count));

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial bool IsAdding { get; set; }

    private bool CanAdd() => !IsAdding && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task Add()
    {
        IsAdding = true;
        var added = 0;
        foreach (var row in Rows.Where(r => r.IsSelected).ToList())
        {
            var detection = row.Game.Detection;
            try
            {
                await _library.AddAsync(new AddGameRequest
                {
                    Title = string.IsNullOrWhiteSpace(row.Title) ? detection.SuggestedTitle : row.Title.Trim(),
                    Kind = detection.Kind,
                    InstallDirectory = detection.InstallDirectory,
                    MainExecutable = detection.MainExecutable!,
                    AdditionalExecutables = detection.ConfigurationTools,
                });
                added++;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
            {
                _shell.Error(ex);
            }
        }

        _dialog.Dismiss();
        _shell.Success(Format.Text("BatchAdd.Added", ("count", added)));
    }

    [RelayCommand]
    private void SelectAll(bool selected)
    {
        foreach (var row in Rows)
        {
            row.IsSelected = selected;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        // Disposed once the scan has finished.
        if (IsScanning)
        {
            _cancel.Cancel();
        }

        _dialog.Dismiss();
    }

    public void Dispose() => _cancel.Dispose();

    private async Task ScanAsync()
    {
        var known = (await _library.GetAllAsync())
            .SelectMany(g => g.LaunchProfiles.Select(p => p.ResolveExecutablePath(g.InstallDirectory)))
            .ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var progress = new Progress<string>(folder => CurrentFolder = folder);
        try
        {
            var found = await Task.Run(() => LibraryScanner.Scan(Folder, OperatingSystem.IsWindows(), known, progress, _cancel.Token));
            foreach (var game in found)
            {
                Rows.Add(new ScannedGameRow(game, OnSelectionChanged));
            }
        }
        catch (OperationCanceledException)
        {
            Dispose();
            return;
        }

        Dispose();
        IsScanning = false;
        OnSelectionChanged();
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(HasNone));
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(AddText));
        AddCommand.NotifyCanExecuteChanged();
    }
}
