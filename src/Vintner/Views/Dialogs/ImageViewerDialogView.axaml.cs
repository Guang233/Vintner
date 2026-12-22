using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vintner.ViewModels.Dialogs;

namespace Vintner.Views.Dialogs;

public partial class ImageViewerDialogView : UserControl
{
    public ImageViewerDialogView()
    {
        InitializeComponent();
    }

    // The arrow keys work at once, without a click first.
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Focus(NavigationMethod.Unspecified);
    }

    // The buttons handle their own clicks; everything else closes the picture.
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!e.Handled && e.InitialPressMouseButton == MouseButton.Left)
        {
            (DataContext as ImageViewerDialogViewModel)?.CloseCommand.Execute(null);
        }
    }
}
