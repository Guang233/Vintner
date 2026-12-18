using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Vintner.ViewModels.Pages;

namespace Vintner.Views.Pages;

public partial class SteamPageView : UserControl
{
    public SteamPageView()
    {
        InitializeComponent();
    }

    // A tap anywhere on a row ticks it; the check box itself toggles on its own.
    private static bool IsOnCheckBox(TappedEventArgs e) =>
        e.Source is Control source && source.FindAncestorOfType<CheckBox>(includeSelf: true) is not null;

    private void OnAppRowTapped(object? sender, TappedEventArgs e)
    {
        if (!IsOnCheckBox(e) && sender is Control { DataContext: SteamAppRow { CanSelect: true } row })
        {
            row.IsSelected = !row.IsSelected;
        }
    }

    private void OnShortcutRowTapped(object? sender, TappedEventArgs e)
    {
        if (!IsOnCheckBox(e) && sender is Control { DataContext: ShortcutRow { CanSelect: true } row })
        {
            row.IsSelected = !row.IsSelected;
        }
    }
}
