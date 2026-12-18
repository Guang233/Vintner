using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.VisualTree;
using Material.Icons;
using Vintner.Services.Shell;

namespace Vintner.Views.Shell;

public partial class ToastView : UserControl
{
    public static readonly IValueConverter GlyphOf = new FuncValueConverter<ToastKind, MaterialIconKind>(kind => kind switch
    {
        ToastKind.Success => MaterialIconKind.CheckCircleOutline,
        ToastKind.Warning => MaterialIconKind.AlertOutline,
        ToastKind.Error => MaterialIconKind.AlertCircleOutline,
        _ => MaterialIconKind.InformationOutline,
    });

    public static readonly IValueConverter IsKind = new FuncValueConverter<ToastKind, object?, bool>((kind, expected) => expected is ToastKind k && kind == k);

    public ToastView()
    {
        InitializeComponent();
        Card.PointerEntered += (_, _) => (DataContext as ToastViewModel)?.SetHovered(true);
        Card.PointerExited += (_, _) => (DataContext as ToastViewModel)?.SetHovered(false);
        Card.PointerReleased += OnCardReleased;
    }

    // A click on the toast, outside its buttons and text selection, expands or dismisses it.
    private void OnCardReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left || DataContext is not ToastViewModel toast)
        {
            return;
        }

        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is null &&
            source.FindAncestorOfType<SelectableTextBlock>(includeSelf: true) is null)
        {
            toast.ActivateCommand.Execute(null);
        }
    }
}
