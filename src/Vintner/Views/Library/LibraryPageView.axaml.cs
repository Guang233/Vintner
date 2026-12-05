using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Vintner.ViewModels.Library;

namespace Vintner.Views.Library;

public partial class LibraryPageView : UserControl
{
    public LibraryPageView()
    {
        InitializeComponent();
    }

    /// <summary>Clicking a card or row opens the game's details, unless a button inside was clicked.</summary>
    private void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        if ((sender as Control)?.DataContext is GameItemViewModel item)
        {
            item.ShowDetailsCommand.Execute(null);
        }
    }
}
