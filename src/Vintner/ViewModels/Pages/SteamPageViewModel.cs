using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Vintner.Core.Library;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Pages;

/// <summary>An installed Steam app on the Steam page.</summary>
public sealed partial class SteamAppRow : ViewModelBase
{
    public SteamAppRow(SteamLibraryApp app, bool imported, ImageLoader images)
    {
        App = app;
        IsImported = imported;
        LoadAsync(images).Forget();
    }

    public SteamLibraryApp App { get; }

    public string Title => App.Title;

    /// <summary>Where the game is, as the row's second line; size and app ID are separate texts.</summary>
    public string Details => App.Manifest.LibraryFolder;

    public string SizeText => App.Manifest.SizeOnDisk > 0 ? Format.Size(App.Manifest.SizeOnDisk) : string.Empty;

    public string AppIdText => Format.Text("Steam.AppId", ("id", App.AppId.ToString(CultureInfo.InvariantCulture)));

    public bool IsOther => App.Category == SteamAppCategory.Other;

    public string TypeText => App.Type is { Length: > 0 } type
        ? Localizer.Instance.TryGet("Steam.Type." + type) ?? type
        : string.Empty;

    public bool IsUpdating => !App.Manifest.IsFullyInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    public partial bool IsImported { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool CanSelect => !IsImported;

    [ObservableProperty]
    public partial Bitmap? Thumbnail { get; set; }

    private async Task LoadAsync(ImageLoader images)
    {
        var art = await Task.Run(() => SteamFiles.FindLocalArtwork(App.Install.Root, App.AppId, SteamLanguage.FromCulture(Localizer.Instance.Culture.Name)));
        Thumbnail = await images.LoadAsync(art.Cover, 96);
    }
}

/// <summary>A non-Steam game found in Steam's shortcuts (docs/modules/01-library.md §6).</summary>
public sealed partial class ShortcutRow(SteamShortcut shortcut, bool imported) : ViewModelBase
{
    public SteamShortcut Shortcut { get; } = shortcut;

    public string Name => Shortcut.Name;

    public string Executable => Shortcut.Executable;

    public string ToolText => Shortcut.CompatTool ?? string.Empty;

    public bool HasTool => Shortcut.CompatTool is not null;

    public bool HasPrefix => Shortcut.CompatDataPath is not null;

    public bool IsMissing => !Shortcut.ExecutableExists;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    public partial bool IsImported { get; set; } = imported;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool CanSelect => !IsImported && !IsMissing;
}

/// <summary>Steam library import and sync (docs/modules/07-steam.md §3).</summary>
public sealed partial class SteamPageViewModel : PageViewModel
{
    private readonly SteamService _steam;
    private readonly LibraryService _library;
    private readonly ISettingsService _settings;
    private readonly ImageLoader _images;
    private readonly UiShell _shell;
    private readonly List<SteamAppRow> _all = [];

    private readonly SteamShortcutImporter _shortcuts;

    public SteamPageViewModel(
        SteamService steam, LibraryService library, ISettingsService settings, ImageLoader images, UiShell shell, SteamShortcutImporter shortcuts)
        : base("Nav.Steam", MaterialIconKind.Steam)
    {
        _shortcuts = shortcuts;
        _steam = steam;
        _library = library;
        _settings = settings;
        _images = images;
        _shell = shell;
        Libraries = [OptionItem.Localized(string.Empty, "Steam.AllLibraries")];
        SelectedLibrary = Libraries[0];

        _steam.Scanned += (_, result) => Dispatcher.UIThread.Post(() => ShowAsync(result).Forget());
        _library.Changed += (_, change) => Dispatcher.UIThread.Post(() => OnLibraryChanged(change));
        Localizer.Instance.CultureChanged += (_, _) => OnPropertyChanged(nameof(StatusText));
        if (_steam.LastScan is { } last)
        {
            ShowAsync(last).Forget();
        }
        else
        {
            RefreshAsync(sync: false).Forget();
        }
    }

    public ObservableCollection<SteamAppRow> Apps { get; } = [];

    // ---- Non-Steam games ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGamesSection), nameof(IsShortcutsSection), nameof(ShowEmpty))]
    public partial int Section { get; set; }

    public bool IsGamesSection => IsFound && Section == 0;

    public bool IsShortcutsSection => IsFound && Section == 1;

    public ObservableCollection<ShortcutRow> Shortcuts { get; } = [];

    public bool HasNoShortcuts => Shortcuts.Count == 0;

    [ObservableProperty]
    public partial bool ReusePrefixes { get; set; } = true;

    [RelayCommand]
    private async Task ImportShortcuts()
    {
        var rows = Shortcuts.Where(r => r.IsSelected && r.CanSelect).ToList();
        var imported = 0;
        foreach (var row in rows)
        {
            try
            {
                await _shortcuts.ImportAsync(row.Shortcut, ReusePrefixes);
                row.IsImported = true;
                row.IsSelected = false;
                imported++;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                _shell.Error(ex);
            }
        }

        if (imported > 0)
        {
            _shell.Success(Format.Text("Steam.Shortcuts.Imported", ("count", imported)));
        }
    }

    private async Task LoadShortcutsAsync()
    {
        var shortcuts = await _shortcuts.GetShortcutsAsync();
        var games = await _library.GetAllAsync();
        var known = games.SelectMany(g => g.LaunchProfiles.Select(p => p.ResolveExecutablePath(g.InstallDirectory))).ToHashSet(StringComparer.Ordinal);
        Shortcuts.Clear();
        foreach (var shortcut in shortcuts.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Shortcuts.Add(new ShortcutRow(shortcut, known.Contains(shortcut.Executable)));
        }

        OnPropertyChanged(nameof(HasNoShortcuts));
    }

    [ObservableProperty]
    public partial IReadOnlyList<OptionItem> Libraries { get; private set; }

    [ObservableProperty]
    public partial OptionItem SelectedLibrary { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowOther { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotFound), nameof(ShowEmpty))]
    public partial bool IsBusy { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNotFound), nameof(ShowEmpty), nameof(StatusText), nameof(IsFound), nameof(IsGamesSection), nameof(IsShortcutsSection))]
    public partial SteamScanResult? Scan { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ImportSelectedText))]
    public partial int SelectedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotImported))]
    public partial int NotImportedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImported))]
    public partial int ImportedCount { get; private set; }

    public bool HasImported => ImportedCount > 0;

    public bool HasNotImported => NotImportedCount > 0;

    public bool IsFound => Scan is { Installs.Count: > 0 };

    public bool ShowNotFound => !IsBusy && Scan is { Installs.Count: 0 };

    public bool ShowEmpty => !IsBusy && IsGamesSection && Apps.Count == 0;

    public bool HasSelection => SelectedCount > 0;

    public string ImportSelectedText => Format.Text("Steam.ImportSelected", ("count", SelectedCount));

    public string StatusText
    {
        get
        {
            if (Scan is not { Installs.Count: > 0 } scan)
            {
                return string.Empty;
            }

            var installs = string.Join(", ", scan.Installs.Select(i => $"{Localizer.Instance["Steam.Kind." + i.Kind]} ({i.Root})"));
            return Format.Text(
                "Steam.Status",
                ("installs", installs),
                ("accounts", scan.Accounts.Count),
                ("games", scan.Apps.Count(a => a.Category == SteamAppCategory.Game)));
        }
    }

    /// <summary>Re-scans; with <paramref name="sync"/> also updates installed state and Steam play time.</summary>
    public async Task RefreshAsync(bool sync)
    {
        IsBusy = true;
        try
        {
            if (sync)
            {
                var result = await _steam.SyncAsync();
                if (result.Imported + result.Uninstalled + result.Restored + result.EstimatedSessions > 0)
                {
                    _shell.Info(Format.Text(
                        "Steam.Synced",
                        ("imported", result.Imported),
                        ("uninstalled", result.Uninstalled),
                        ("restored", result.Restored),
                        ("sessions", result.EstimatedSessions)));
                }
            }
            else
            {
                await _steam.ScanAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _shell.Error(ex);
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task Refresh() => RefreshAsync(sync: true);

    [RelayCommand]
    private Task ImportSelected() => ImportAsync(_all.Where(r => r.IsSelected && !r.IsImported).ToList());

    [RelayCommand]
    private Task ImportAll() => ImportAsync(_all.Where(r => !r.IsImported && !r.IsOther).ToList());

    [RelayCommand]
    private void SelectAll()
    {
        var select = Apps.Any(r => r.CanSelect && !r.IsSelected);
        foreach (var row in Apps.Where(r => r.CanSelect))
        {
            row.IsSelected = select;
        }
    }

    [RelayCommand]
    private void RemoveAll()
    {
        if (ImportedCount == 0)
        {
            return;
        }

        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Localizer.Instance["Steam.RemoveAll.Title"],
            Format.Text("Steam.RemoveAll.Message", ("count", ImportedCount)),
            Localizer.Instance["Common.Remove"],
            async _ =>
            {
                var removed = await _steam.RemoveAllAsync();
                _shell.Success(Format.Text("Steam.RemoveAll.Done", ("count", removed)));
            }));
    }

    [RelayCommand]
    private async Task ChooseRoot()
    {
        var folder = await UiShell.PickFolderAsync("Steam.ChooseRoot");
        if (folder is null)
        {
            return;
        }

        await _settings.UpdateAsync(s => s with { Steam = s.Steam with { CustomRoot = folder } });
        await RefreshAsync(sync: false);
    }

    private async Task ImportAsync(List<SteamAppRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var imported = await _steam.ImportAsync(rows.Select(r => r.App));
            _shell.Success(Format.Text("Steam.Imported", ("count", imported.Count)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _shell.Error(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ShowAsync(SteamScanResult scan)
    {
        var games = await _library.GetAllAsync();
        var imported = games.Where(g => g.SteamAppId is not null).Select(g => g.SteamAppId!.Value).ToHashSet();
        foreach (var row in _all)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        _all.Clear();
        foreach (var app in scan.Apps)
        {
            var row = new SteamAppRow(app, imported.Contains(app.AppId), _images);
            row.PropertyChanged += OnRowChanged;
            _all.Add(row);
        }

        var selected = SelectedLibrary.Value as string;
        Libraries =
        [
            OptionItem.Localized(string.Empty, "Steam.AllLibraries"),
            .. scan.Apps.Select(a => a.Manifest.LibraryFolder).Distinct(StringComparer.Ordinal).Select(f => OptionItem.Fixed(f, f)),
        ];
        SelectedLibrary = Libraries.FirstOrDefault(l => (string)l.Value == selected) ?? Libraries[0];
        Scan = scan;
        IsBusy = false;
        ApplyFilter();
        LoadShortcutsAsync().Forget();
    }

    private void OnLibraryChanged(LibraryChange change)
    {
        if (change.Kind == LibraryChangeKind.Reloaded)
        {
            RefreshAsync(sync: false).Forget();
            return;
        }

        if (change.Kind == LibraryChangeKind.Added && change.Game?.SteamAppId is { } added)
        {
            foreach (var row in _all.Where(r => r.App.AppId == added))
            {
                row.IsImported = true;
                row.IsSelected = false;
            }
        }
        else if (change.Kind == LibraryChangeKind.Removed)
        {
            RefreshImportedAsync().Forget();
            return;
        }

        UpdateCounts();
    }

    private async Task RefreshImportedAsync()
    {
        var imported = (await _library.GetAllAsync()).Where(g => g.SteamAppId is not null).Select(g => g.SteamAppId!.Value).ToHashSet();
        foreach (var row in _all)
        {
            row.IsImported = imported.Contains(row.App.AppId);
        }

        UpdateCounts();
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SteamAppRow.IsSelected) or nameof(SteamAppRow.IsImported))
        {
            UpdateCounts();
        }
    }

    private void UpdateCounts()
    {
        SelectedCount = _all.Count(r => r.IsSelected && !r.IsImported);
        NotImportedCount = _all.Count(r => !r.IsImported && !r.IsOther);
        ImportedCount = _all.Count(r => r.IsImported);
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnShowOtherChanged(bool value) => ApplyFilter();

    partial void OnSelectedLibraryChanged(OptionItem value) => ApplyFilter();

    private void ApplyFilter()
    {
        var library = SelectedLibrary?.Value as string;
        var query = SearchText.Trim();
        Apps.Clear();
        foreach (var row in _all)
        {
            if ((ShowOther || !row.IsOther)
                && (string.IsNullOrEmpty(library) || row.App.Manifest.LibraryFolder == library)
                && (query.Length == 0 || row.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                      || row.App.AppId.ToString(CultureInfo.InvariantCulture) == query))
            {
                Apps.Add(row);
            }
        }

        UpdateCounts();
        OnPropertyChanged(nameof(ShowEmpty));
    }
}
