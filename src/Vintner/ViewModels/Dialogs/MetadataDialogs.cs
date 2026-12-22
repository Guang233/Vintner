using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Games;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;
using Vintner.Localization;
using Vintner.Services;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>A search result row with a lazily loaded thumbnail.</summary>
public sealed partial class CandidateRow : ViewModelBase
{
    public CandidateRow(MetadataCandidate candidate, ImageLoader images, bool blurNsfw)
    {
        Candidate = candidate;
        IsBlurred = blurNsfw && candidate.IsNsfw;
        LoadAsync(images).Forget();
    }

    public MetadataCandidate Candidate { get; }

    public string Title => Candidate.Title;

    public string? Subtitle => Candidate.OriginalTitle is { } original && original != Candidate.Title ? original : null;

    /// <summary>Where the candidate comes from; year and developers are separate texts.</summary>
    public string Details => Candidate.Provider.ToString();

    public string? YearText => Candidate.Year?.ToString(System.Globalization.CultureInfo.CurrentCulture);

    public string DevelopersText => Format.List(Candidate.Developers.Take(2));

    public string ConfidenceText => $"{Candidate.Confidence:P0}";

    public bool IsBlurred { get; }

    [ObservableProperty]
    public partial Bitmap? Thumbnail { get; set; }

    private async Task LoadAsync(ImageLoader images) => Thumbnail = await images.LoadAsync(Candidate.ThumbnailUrl, 120);
}

/// <summary>Manual metadata matching (docs/modules/06-metadata.md §5, "pending" and "not found").</summary>
public sealed partial class MatchDialogViewModel : ViewModelBase
{
    private readonly IDialog _dialog;
    private readonly MetadataService _metadata;
    private readonly ImageLoader _images;
    private readonly Game _game;
    private readonly Func<MetadataCandidate, Task> _apply;
    private readonly bool _blur;

    public MatchDialogViewModel(IDialog dialog, MetadataService metadata, ImageLoader images, Game game, NsfwMode nsfw, Func<MetadataCandidate, Task> apply)
    {
        _dialog = dialog;
        _metadata = metadata;
        _images = images;
        _game = game;
        _apply = apply;
        _blur = nsfw != NsfwMode.Show;
        Query = game.Title;
        Providers =
        [
            OptionItem.Localized(string.Empty, "Metadata.Provider.All"),
            .. metadata.Providers.Where(p => p.IsAvailable).Select(p => OptionItem.Fixed(p.Id.ToString(), p.Id.ToString())),
        ];
        SelectedProvider = Providers[0];
        _ = Search();
    }

    public IReadOnlyList<OptionItem> Providers { get; }

    [ObservableProperty]
    public partial OptionItem SelectedProvider { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; }

    public ObservableCollection<CandidateRow> Results { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial bool IsSearching { get; set; }

    public bool ShowEmpty => !IsSearching && Results.Count == 0;

    [RelayCommand]
    private async Task Search()
    {
        IsSearching = true;
        Results.Clear();
        try
        {
            MetadataProviderId? only = Enum.TryParse<MetadataProviderId>((string)SelectedProvider.Value, out var id) ? id : null;
            var results = await _metadata.SearchAsync(_game, Query, only);
            foreach (var candidate in results.Take(30))
            {
                Results.Add(new CandidateRow(candidate, _images, _blur));
            }
        }
        finally
        {
            IsSearching = false;
        }
    }

    [RelayCommand]
    private async Task Choose(CandidateRow row)
    {
        _dialog.Dismiss();
        await _apply(row.Candidate);
    }

    [RelayCommand]
    private static void Open(CandidateRow row)
    {
        if (row.Candidate.Url is { } url)
        {
            UiShell.OpenUrl(url);
        }
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();

    partial void OnSelectedProviderChanged(OptionItem value) => _ = Search();
}

/// <summary>An artwork candidate tile.</summary>
public sealed partial class ArtworkRow : ViewModelBase
{
    public ArtworkRow(MediaRef media, ImageLoader images, bool blurNsfw, int width = 240)
    {
        Media = media;
        IsBlurred = blurNsfw && media.IsNsfw;
        LoadAsync(images, width).Forget();
    }

    public MediaRef Media { get; }

    public string Source => Media.Source ?? string.Empty;

    public bool IsBlurred { get; }

    [ObservableProperty]
    public partial Bitmap? Thumbnail { get; set; }

    private async Task LoadAsync(ImageLoader images, int width) => Thumbnail = await images.LoadAsync(Media.ThumbnailUrl ?? Media.Display, width);
}

/// <summary>Cover / background / logo picker (FR-META-06).</summary>
public sealed partial class ArtworkDialogViewModel : ViewModelBase
{
    private readonly IDialog _dialog;
    private readonly MetadataService _metadata;
    private readonly ImageLoader _images;
    private readonly Game _game;
    private readonly UiShell _shell;
    private readonly bool _blur;

    public ArtworkDialogViewModel(IDialog dialog, MetadataService metadata, ImageLoader images, Game game, MediaKind kind, NsfwMode nsfw, UiShell shell)
    {
        _dialog = dialog;
        _metadata = metadata;
        _images = images;
        _game = game;
        _shell = shell;
        _blur = nsfw != NsfwMode.Show;
        Kinds = Enum.GetValues<MediaKind>().Select(k => OptionItem.Localized(k, $"Metadata.Media.{k}")).ToList();
        SelectedKind = Kinds.First(k => (MediaKind)k.Value == kind);
    }

    public IReadOnlyList<OptionItem> Kinds { get; }

    [ObservableProperty]
    public partial OptionItem SelectedKind { get; set; }

    public ObservableCollection<ArtworkRow> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    public partial bool IsLoading { get; set; }

    public bool ShowEmpty => !IsLoading && Items.Count == 0;

    public bool NeedsSteamGridDb => !_metadata.HasArtworkProvider;

    private MediaKind Kind => (MediaKind)SelectedKind.Value;

    [RelayCommand]
    private async Task Choose(ArtworkRow row)
    {
        _dialog.Dismiss();
        await RunAsync(() => _metadata.SetArtworkAsync(_game.Id, Kind, row.Media));
    }

    [RelayCommand]
    private async Task PickFile()
    {
        var file = await UiShell.PickFileAsync("Metadata.Artwork.Picker");
        if (file is null)
        {
            return;
        }

        _dialog.Dismiss();
        await RunAsync(() => _metadata.SetArtworkAsync(_game.Id, Kind, new MediaRef { LocalPath = file, Source = "User" }));
    }

    [RelayCommand]
    private async Task Remove()
    {
        _dialog.Dismiss();
        await RunAsync(() => _metadata.ClearArtworkAsync(_game.Id, Kind));
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();

    partial void OnSelectedKindChanged(OptionItem value) => LoadAsync().Forget();

    private async Task LoadAsync()
    {
        IsLoading = true;
        Items.Clear();
        try
        {
            foreach (var media in await _metadata.GetArtworkCandidatesAsync(_game, Kind))
            {
                Items.Add(new ArtworkRow(media, _images, _blur));
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or ArgumentException or TaskCanceledException)
        {
            _shell.Error(ex);
        }
    }
}
