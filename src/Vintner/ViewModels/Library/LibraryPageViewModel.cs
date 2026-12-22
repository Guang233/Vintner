using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Detection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Settings;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Library;

public enum LibraryFilter
{
    All,
    Favorites,
    Recent,
    Hidden,
}

/// <summary>Icons of collection chips: smart collections show a filter icon.</summary>
public static class LibraryChipIcons
{
    public static readonly Avalonia.Data.Converters.IValueConverter Converter =
        new Avalonia.Data.Converters.FuncValueConverter<bool, MaterialIconKind>(smart => smart ? MaterialIconKind.FilterVariant : MaterialIconKind.FolderStarOutline);
}

/// <summary>A tag of the library as a toggle chip; ticked tags narrow the grid to games with all of them.</summary>
public sealed partial class TagChip(string name, int count) : ViewModelBase
{
    public string Name { get; } = name;

    /// <summary>Games with this tag.</summary>
    public int Count { get; } = count;

    public string CountText => Format.Text("Library.Tag.Count", ("n", Count));

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A filter chip: a built-in filter or a collection.</summary>
public sealed class LibraryChip : ViewModelBase
{
    private readonly string? _labelKey;

    public LibraryChip(LibraryFilter filter)
    {
        Value = filter;
        _labelKey = $"Library.Filter.{filter}";
    }

    public LibraryChip(GameCollection collection)
    {
        Value = collection;
        Collection = collection;
    }

    /// <summary>A <see cref="LibraryFilter"/> or a <see cref="GameCollection"/>.</summary>
    public object Value { get; }

    public GameCollection? Collection { get; }

    public bool IsCollection => Collection is not null;

    public bool IsSmart => Collection?.IsSmart == true;

    public string Label => Collection?.Name ?? Localizer.Instance[_labelKey!];

    public void RefreshLabel() => OnPropertyChanged(nameof(Label));
}

public sealed partial class LibraryPageViewModel : PageViewModel
{
    private readonly LibraryService _library;
    private readonly GameSessionService _sessions;
    private readonly ISettingsService _settings;
    private readonly GameActions _actions;
    private readonly UiShell _shell;
    private readonly IServiceProvider _services;
    private readonly CollectionService _collections;
    private readonly Dictionary<Guid, GameItemViewModel> _items = [];
    private readonly DispatcherTimer _clock;
    private bool _syncing;

    public LibraryPageViewModel(
        LibraryService library,
        GameSessionService sessions,
        ISettingsService settings,
        GameActions actions,
        UiShell shell,
        IServiceProvider services,
        CollectionService collections)
        : base("Nav.Library", MaterialIconKind.GamepadVariantOutline)
    {
        _collections = collections;
        _library = library;
        _sessions = sessions;
        _settings = settings;
        _actions = actions;
        _shell = shell;
        _services = services;

        Filters = [.. Enum.GetValues<LibraryFilter>().Select(f => new LibraryChip(f))];
        SortOptions = Enum.GetValues<LibrarySortOrder>().Select(s => OptionItem.Localized(s, $"Library.Sort.{s}")).ToList();
        SelectedFilter = Filters[0];
        _syncing = true;
        SelectedSort = SortOptions.First(o => (LibrarySortOrder)o.Value == settings.Current.Library.SortOrder);
        IsListView = settings.Current.Library.ViewMode == LibraryViewMode.List;
        _syncing = false;

        _library.Changed += (_, change) => Dispatcher.UIThread.Post(() => OnLibraryChanged(change));
        _collections.Changed += (_, _) => Dispatcher.UIThread.Post(() => LoadCollectionsAsync().Forget());
        LoadCollectionsAsync().Forget();
        _sessions.SessionChanged += (_, session) => Dispatcher.UIThread.Post(() => OnSessionChanged(session));
        _actions.DetailsRequested += (_, id) => OpenDetails(id);
        _actions.PreparationChanged += (_, e) => Dispatcher.UIThread.Post(() =>
        {
            if (_items.TryGetValue(e.GameId, out var item))
            {
                item.Preparation = e.Task;
            }
        });
        _actions.LogsRequested += (_, id) =>
        {
            OpenDetails(id);
            Detail?.ShowLogs();
        };
        _actions.RuntimeRequested += (_, id) =>
        {
            OpenDetails(id);
            Detail?.ShowRuntime();
        };
        _actions.LaunchSettingsRequested += (_, id) =>
        {
            OpenDetails(id);
            Detail?.ShowLaunchSettings();
        };
        _actions.SavesRequested += (_, id) =>
        {
            OpenDetails(id);
            Detail?.ShowSaves();
        };
        Flow.GameAdded += (_, game) => OpenDetails(game.Id);
        Localizer.Instance.CultureChanged += (_, _) =>
        {
            foreach (var chip in Filters)
            {
                chip.RefreshLabel();
            }

            foreach (var option in SortOptions)
            {
                option.RefreshLabel();
            }

            foreach (var item in _items.Values)
            {
                item.RefreshTexts();
            }
        };

        var nsfw = settings.Current.Metadata.Nsfw;
        settings.Changed += (_, current) => Dispatcher.UIThread.Post(() =>
        {
            if (current.Metadata.Nsfw != nsfw)
            {
                nsfw = current.Metadata.Nsfw;
                foreach (var item in _items.Values)
                {
                    item.RefreshTexts();
                }
            }
        });

        _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => TickRunning());
        LoadAsync().Forget();
    }

    /// <summary>Games after filtering, searching and sorting.</summary>
    public ObservableCollection<GameItemViewModel> Visible { get; } = [];

    /// <summary>Built-in filters followed by collections.</summary>
    public ObservableCollection<LibraryChip> Filters { get; }

    /// <summary>Most used tags, as chips after the filters (Figma "Library v2").</summary>
    public ObservableCollection<TagChip> TagChips { get; } = [];

    public bool HasTagChips => TagChips.Count > 0;

    /// <summary>How many tags are offered as chips; the rest are reachable through search.</summary>
    public const int TagChipCount = 8;

    /// <summary>Rebuilds the tag chips from the library, keeping the ticked ones.</summary>
    private void RebuildTagChips()
    {
        var selected = TagChips.Where(c => c.IsSelected).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tags = _items.Values.Where(i => !i.IsHidden)
            .SelectMany(i => i.Game.Tags.Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.First(), Count: g.Count()))
            .OrderByDescending(t => t.Count).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(TagChipCount)
            .ToList();

        // Ticked tags stay even when they drop out of the top, so a filter never vanishes under the user.
        foreach (var name in selected.Where(n => !tags.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase))))
        {
            tags.Add((name, _items.Values.Count(i => i.Game.Tags.Contains(name, StringComparer.OrdinalIgnoreCase))));
        }

        if (tags.Select(t => t.Name).SequenceEqual(TagChips.Select(c => c.Name)))
        {
            return;
        }

        foreach (var chip in TagChips)
        {
            chip.PropertyChanged -= OnTagChipChanged;
        }

        TagChips.Clear();
        foreach (var (name, count) in tags)
        {
            var chip = new TagChip(name, count) { IsSelected = selected.Contains(name) };
            chip.PropertyChanged += OnTagChipChanged;
            TagChips.Add(chip);
        }

        OnPropertyChanged(nameof(HasTagChips));
    }

    private void OnTagChipChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TagChip.IsSelected))
        {
            Refilter(deal: true);
        }
    }

    public IReadOnlyList<OptionItem> SortOptions { get; }

    [ObservableProperty]
    public partial LibraryChip SelectedFilter { get; set; }

    [ObservableProperty]
    public partial OptionItem SelectedSort { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsListView { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial GameDetailViewModel? Detail { get; set; }

    public bool HasDetail => Detail is not null;

    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    public int TotalCount => _items.Count;

    public bool IsLibraryEmpty => IsLoaded && _items.Count == 0;

    public bool HasNoResults => IsLoaded && _items.Count > 0 && Visible.Count == 0;

    partial void OnSelectedFilterChanged(LibraryChip value) => Refilter(deal: true);

    /// <summary>Raised when the user changed what the grid shows (filter, tags, sort, view); the view deals the cards in.</summary>
    public event EventHandler? Dealt;

    /// <summary>Rebuilds the collection chips, keeping the selected one.</summary>
    private async Task LoadCollectionsAsync()
    {
        var collections = await _collections.GetAllAsync();
        var selected = SelectedFilter.Collection?.Id;
        for (var i = Filters.Count - 1; i >= 0; i--)
        {
            if (Filters[i].IsCollection)
            {
                Filters.RemoveAt(i);
            }
        }

        LibraryChip? reselect = null;
        foreach (var collection in collections)
        {
            var chip = new LibraryChip(collection);
            Filters.Add(chip);
            if (collection.Id == selected)
            {
                reselect = chip;
            }
        }

        if (selected is not null)
        {
            SelectedFilter = reselect ?? Filters[0];
        }

        Refilter();
    }

    [RelayCommand]
    private Task NewCollection() => ShowCollectionEditorAsync(null, smart: false);

    [RelayCommand]
    private Task NewSmartCollection() => ShowCollectionEditorAsync(null, smart: true);

    [RelayCommand]
    private Task EditCollection(LibraryChip chip) => chip.Collection is { } collection ? ShowCollectionEditorAsync(collection, collection.IsSmart) : Task.CompletedTask;

    [RelayCommand]
    private void DeleteCollection(LibraryChip chip)
    {
        if (chip.Collection is not { } collection)
        {
            return;
        }

        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Format.Text("Collection.Delete.Title", ("name", collection.Name)),
            Localizer.Instance["Collection.Delete.Message"],
            Localizer.Instance["Common.Delete"],
            _ => _collections.DeleteAsync(collection.Id)));
    }

    private async Task ShowCollectionEditorAsync(GameCollection? collection, bool smart)
    {
        var games = await _library.GetAllAsync();
        _shell.ShowDialog(dialog => new CollectionEditorDialogViewModel(dialog, _collections, games, collection, smart));
    }

    partial void OnSearchTextChanged(string value) => Refilter();

    partial void OnSelectedSortChanged(OptionItem value)
    {
        OnPropertyChanged(nameof(SortTooltip));
        Refilter(deal: true);
        if (!_syncing)
        {
            _settings.UpdateAsync(s => s with { Library = s.Library with { SortOrder = (LibrarySortOrder)value.Value } }).Forget();
        }
    }

    partial void OnIsListViewChanged(bool value)
    {
        Dealt?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(ViewToggleIcon));
        OnPropertyChanged(nameof(ViewToggleTooltip));
        if (!_syncing)
        {
            _settings.UpdateAsync(s => s with { Library = s.Library with { ViewMode = value ? LibraryViewMode.List : LibraryViewMode.Grid } }).Forget();
        }
    }

    [RelayCommand]
    private async Task AddFile()
    {
        var path = await UiShell.PickFileAsync("Library.Picker.File");
        if (path is not null)
        {
            await AddFromPathAsync(path);
        }
    }

    [RelayCommand]
    private async Task AddFolder()
    {
        var path = await UiShell.PickFolderAsync("Library.Picker.Folder");
        if (path is not null)
        {
            await AddFromPathAsync(path);
        }
    }

    /// <summary>Batch add (FR-LIB-05).</summary>
    [RelayCommand]
    private async Task ScanFolder()
    {
        if (await UiShell.PickFolderAsync("Library.Picker.ScanFolder") is { } folder)
        {
            ShowBatchAdd(folder);
        }
    }

    public void ShowBatchAdd(string folder) =>
        _shell.ShowDialog(dialog => new BatchAddDialogViewModel(dialog, folder, _library, _shell));

    [RelayCommand]
    private async Task Install()
    {
        if (await UiShell.PickFileAsync("Library.Picker.Installer") is { } path)
        {
            if (Flow.IsArchive(path))
            {
                await Flow.OpenArchiveAsync(path, AddExtractedAsync);
                return;
            }

            Flow.ShowInstaller(path);
        }
    }

    [RelayCommand]
    private async Task ImportArchive()
    {
        if (await UiShell.PickFileAsync("Library.Picker.Archive") is { } path)
        {
            await Flow.OpenArchiveAsync(path, AddExtractedAsync);
        }
    }

    private InstallFlow Flow => _services.GetRequiredService<InstallFlow>();

    /// <summary>After extraction: run the installer if that is all the archive contained, otherwise add the game.</summary>
    private async Task AddExtractedAsync(string directory)
    {
        var detection = await Task.Run(() => GameDetector.Detect(directory, OperatingSystem.IsWindows()));
        var installer = detection.Candidates.FirstOrDefault(c => c.Path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))?.Path
                        ?? (detection.LooksLikeInstaller ? detection.MainExecutable : null);
        if (installer is not null && detection.Candidates.Count(c => c.Role == CandidateRole.Main) <= 1)
        {
            Flow.ShowInstaller(installer);
            return;
        }

        // An archive around a disc image.
        if (!detection.IsSuccess && await Task.Run(() => FindDiscImage(directory)) is { } image)
        {
            await Flow.OpenArchiveAsync(image, AddExtractedAsync);
            return;
        }

        await AddFromPathAsync(directory);
    }

    private string? FindDiscImage(string directory) =>
        Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
            .Order(StringComparer.Ordinal)
            .FirstOrDefault(Flow.IsDiscImage);

    [RelayCommand]
    private void CloseDetail() => Detail = null;

    [RelayCommand]
    private void SetGridView() => IsListView = false;

    [RelayCommand]
    private void ToggleView() => IsListView = !IsListView;

    /// <summary>The view button shows the view it switches to.</summary>
    public MaterialIconKind ViewToggleIcon =>
        IsListView ? MaterialIconKind.ViewGridOutline : MaterialIconKind.ViewList;

    public string ViewToggleTooltip => Localizer.Instance[IsListView ? "Library.View.Grid" : "Library.View.List"];

    public string SortTooltip => Format.Text("Library.Sort.Current", ("order", SelectedSort.Label));

    [RelayCommand]
    private void SetListView() => IsListView = true;

    /// <summary>Detects the game at <paramref name="path"/> and adds it, asking for confirmation when needed.</summary>
    public async Task AddFromPathAsync(string path)
    {
        var isWindows = OperatingSystem.IsWindows();
        if (Flow.IsArchive(path))
        {
            await Flow.OpenArchiveAsync(path, AddExtractedAsync);
            return;
        }

        var detection = await Task.Run(() => GameDetector.Detect(path, isWindows));
        switch (detection.Problem)
        {
            case DetectionProblem.IsInstaller:
                Flow.ShowInstaller(path);
                return;
            case DetectionProblem.IsShortcut when isWindows && Vintner.Core.Installation.ShellLinkReader.TryRead(path)?.TargetPath is { } target && File.Exists(target):
                await AddFromPathAsync(target);
                return;
        }

        if (!detection.IsSuccess)
        {
            _shell.Error(LocalizableText.Of("Library.Detect.Failed"), LocalizableText.Of($"Library.Detect.{detection.Problem}"));
            return;
        }

        var existing = await _library.FindByExecutableAsync(detection.MainExecutable!);
        if (existing.Count > 0)
        {
            _shell.Info(Format.Text("Library.AlreadyInLibrary", ("title", existing[0].Title)));
            OpenDetails(existing[0].Id);
            return;
        }

        var needsDialog = detection.NeedsConfirmation || detection.LooksLikeInstaller || detection.Kind == GameKind.Translated;
        if (needsDialog)
        {
            _shell.ShowDialog(dialog => new AddGameDialogViewModel(dialog, detection, AddAsync, installer => Flow.ShowInstaller(installer)));
            return;
        }

        await AddAsync(new AddGameRequest
        {
            Title = detection.SuggestedTitle,
            Kind = detection.Kind,
            InstallDirectory = detection.InstallDirectory,
            MainExecutable = detection.MainExecutable!,
            AdditionalExecutables = detection.ConfigurationTools,
        });
    }

    private async Task AddAsync(AddGameRequest request)
    {
        var game = await _library.AddAsync(request);
        _shell.Success(Format.Text("Library.Added", ("title", game.Title)));
    }

    private async Task LoadAsync()
    {
        var games = await _library.GetAllAsync();
        _items.Clear();
        foreach (var game in games)
        {
            _items[game.Id] = new GameItemViewModel(game, _actions, _sessions.GetActive(game.Id));
        }

        IsLoaded = true;
        RebuildTagChips();
        Refilter(deal: true);
        UpdateClock();
    }

    private void OnLibraryChanged(LibraryChange change)
    {
        switch (change.Kind)
        {
            case LibraryChangeKind.Reloaded:
                Detail = null;
                LoadAsync().Forget();
                return;
            case LibraryChangeKind.Added when change.Game is not null:
                _items[change.GameId] = new GameItemViewModel(change.Game, _actions, _sessions.GetActive(change.GameId));
                break;
            case LibraryChangeKind.Updated when change.Game is not null:
                if (_items.TryGetValue(change.GameId, out var item))
                {
                    item.Update(change.Game);
                }

                Detail?.OnGameChanged(change.Game);
                break;
            case LibraryChangeKind.Removed:
                _items.Remove(change.GameId);
                if (Detail?.Item.Id == change.GameId)
                {
                    Detail = null;
                }

                break;
        }

        RebuildTagChips();
        Refilter();
    }

    private void OnSessionChanged(ActiveSession session)
    {
        if (_items.TryGetValue(session.GameId, out var item))
        {
            item.UpdateSession(session.Phase == MonitorPhase.Ended ? null : session);
        }

        UpdateClock();
    }

    private void OpenDetails(Guid gameId)
    {
        if (!_items.TryGetValue(gameId, out var item))
        {
            return;
        }

        var detail = ActivatorUtilities.CreateInstance<GameDetailViewModel>(_services, item);
        detail.CloseRequested += (_, _) => Detail = null;
        Detail = detail;
    }

    private void TickRunning()
    {
        foreach (var item in _items.Values)
        {
            item.Tick();
        }

        Detail?.Tick();
    }

    private void UpdateClock()
    {
        var anyRunning = _items.Values.Any(i => i.IsActive);
        if (anyRunning && !_clock.IsEnabled)
        {
            _clock.Start();
        }
        else if (!anyRunning && _clock.IsEnabled)
        {
            _clock.Stop();
        }
    }

    private void Refilter(bool deal = false)
    {
        if (!IsLoaded)
        {
            return;
        }

        if (deal)
        {
            Dealt?.Invoke(this, EventArgs.Empty);
        }

        var collection = SelectedFilter.Collection;
        var filter = collection is null ? (LibraryFilter)SelectedFilter.Value : LibraryFilter.All;
        var query = SearchText.Trim();
        var culture = Localizer.Instance.Culture;
        IEnumerable<GameItemViewModel> items = _items.Values;

        items = filter switch
        {
            LibraryFilter.Favorites => items.Where(i => i.IsFavorite && !i.IsHidden),
            LibraryFilter.Recent => items.Where(i => i.Game.EffectiveLastPlayedAt is not null && !i.IsHidden),
            LibraryFilter.Hidden => items.Where(i => i.IsHidden),
            _ => items.Where(i => !i.IsHidden),
        };
        if (collection is not null)
        {
            items = items.Where(i => _collections.Contains(collection, i.Game));
        }

        var tags = TagChips.Where(c => c.IsSelected).Select(c => c.Name).ToList();
        if (tags.Count > 0)
        {
            items = items.Where(i => tags.All(t => i.Game.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)));
        }

        if (query.Length > 0)
        {
            items = items.Where(i => Matches(i.Game, query, culture));
        }

        var comparer = StringComparer.Create(culture, ignoreCase: true);
        items = (filter == LibraryFilter.Recent ? LibrarySortOrder.LastPlayed : (LibrarySortOrder)SelectedSort.Value) switch
        {
            LibrarySortOrder.LastPlayed => items.OrderByDescending(i => i.Game.EffectiveLastPlayedAt ?? DateTimeOffset.MinValue)
                .ThenByDescending(i => i.Game.AddedAt),
            LibrarySortOrder.Playtime => items.OrderByDescending(i => i.SortPlaytimeSeconds),
            LibrarySortOrder.Added => items.OrderByDescending(i => i.Game.AddedAt),
            _ => items.OrderBy(i => i.Game.EffectiveSortTitle, comparer),
        };

        var list = items.ToList();
        if (!deal)
        {
            Visible.Load(list, i => i.Id); // a removed game's neighbours close up
        }
        else if (!list.SequenceEqual(Visible))
        {
            Visible.Clear();
            foreach (var item in list)
            {
                Visible.Add(item);
            }
        }

        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(HasNoResults));
    }

    private static bool Matches(Game game, string query, CultureInfo culture)
    {
        var compare = culture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;
        return compare.IndexOf(game.Title, query, options) >= 0
               || (game.SortTitle is { } sort && compare.IndexOf(sort, query, options) >= 0)
               || (game.OriginalTitle is { } original && compare.IndexOf(original, query, options) >= 0);
    }
}
