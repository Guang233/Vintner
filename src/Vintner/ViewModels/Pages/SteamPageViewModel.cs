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
        _ = LoadAsync(images);
    }

    public SteamLibraryApp App { get; }

    public string Title => App.Title;

    public string Details => string.Join(
        " · ",
        new[] { App.Manifest.LibraryFolder, App.Manifest.SizeOnDisk > 0 ? FormatSize(App.Manifest.SizeOnDisk) : null, App.AppId.ToString(CultureInfo.InvariantCulture) }
            .Where(s => !string.IsNullOrEmpty(s)));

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

    public static string FormatSize(long bytes) => bytes >= 1L << 30
        ? string.Format(CultureInfo.CurrentCulture, "{0:0.0} GB", bytes / (double)(1L << 30))
        : string.Format(CultureInfo.CurrentCulture, "{0:0} MB", bytes / (double)(1L << 20));

    private async Task LoadAsync(ImageLoader images)
    {
        var art = await Task.Run(() => SteamFiles.FindLocalArtwork(App.Install.Root, App.AppId, SteamLanguage.FromCulture(Localizer.Instance.Culture.Name)));
        Thumbnail = await images.LoadAsync(art.Cover, 96);
    }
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

    public SteamPageViewModel(SteamService steam, LibraryService library, ISettingsService settings, ImageLoader images, UiShell shell)
        : base("Nav.Steam", MaterialIconKind.Steam)
    {
        _steam = steam;
        _library = library;
        _settings = settings;
        _images = images;
        _shell = shell;
        Libraries = [OptionItem.Localized(string.Empty, "Steam.AllLibraries")];
        SelectedLibrary = Libraries[0];

        _steam.Scanned += (_, result) => Dispatcher.UIThread.Post(() => _ = ShowAsync(result));
        _library.Changed += (_, change) => Dispatcher.UIThread.Post(() => OnLibraryChanged(change));
        Localizer.Instance.CultureChanged += (_, _) => OnPropertyChanged(nameof(StatusText));
        if (_steam.LastScan is { } last)
        {
            _ = ShowAsync(last);
        }
        else
        {
            _ = RefreshAsync(sync: false);
        }
    }

    public ObservableCollection<SteamAppRow> Apps { get; } = [];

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
    [NotifyPropertyChangedFor(nameof(ShowNotFound), nameof(ShowEmpty), nameof(StatusText), nameof(IsFound))]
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

    public bool ShowEmpty => !IsBusy && IsFound && Apps.Count == 0;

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
    }

    private void OnLibraryChanged(LibraryChange change)
    {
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
            _ = RefreshImportedAsync();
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
