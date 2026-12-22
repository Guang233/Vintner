using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Localization;
using Vintner.Services;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>A picture as large as the window allows, with the others of its row before and after it.</summary>
public sealed partial class ImageViewerDialogViewModel : ViewModelBase
{
    private readonly IDialog _dialog;
    private readonly IReadOnlyList<ArtworkRow> _rows;
    private readonly ImageLoader _images;

    public ImageViewerDialogViewModel(IDialog dialog, IReadOnlyList<ArtworkRow> rows, ArtworkRow current, ImageLoader images)
    {
        ArgumentNullException.ThrowIfNull(rows);
        _dialog = dialog;
        _rows = rows;
        _images = images;
        Index = Math.Max(0, rows.ToList().IndexOf(current));
        ShowAsync().Forget();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
    public partial int Index { get; set; }

    /// <summary>The thumbnail until the full picture is there.</summary>
    [ObservableProperty]
    public partial Bitmap? Picture { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>The full picture could not be loaded (offline, or gone at the source).</summary>
    [ObservableProperty]
    public partial bool HasFailed { get; set; }

    public bool HasSeveral => _rows.Count > 1;

    public string PositionText => Format.Text("Viewer.Position", ("index", Index + 1), ("count", _rows.Count));

    private bool CanGoBack => Index > 0;

    private bool CanGoOn => Index < _rows.Count - 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Previous()
    {
        Index--;
        ShowAsync().Forget();
    }

    [RelayCommand(CanExecute = nameof(CanGoOn))]
    private void Next()
    {
        Index++;
        ShowAsync().Forget();
    }

    [RelayCommand]
    private void Close() => _dialog.Dismiss();

    private async Task ShowAsync()
    {
        var row = _rows[Index];
        Picture = row.Thumbnail;
        HasFailed = false;
        IsLoading = true;
        var full = await _images.LoadAsync(row.Media.Display, ImageLoader.FullSize);

        // Another one was chosen meanwhile.
        if (_rows[Index] != row)
        {
            return;
        }

        IsLoading = false;
        HasFailed = full is null;
        Picture = full ?? row.Thumbnail;
    }
}
