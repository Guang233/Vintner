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
        SortButton.Click += (_, _) => ShowSortMenu();
    }

    // The sort orders as a menu with the current one checked.
    private void ShowSortMenu()
    {
        if (DataContext is not LibraryPageViewModel library)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var option in library.SortOptions)
        {
            var item = new MenuItem { Header = option.Label, ToggleType = MenuItemToggleType.Radio, IsChecked = option == library.SelectedSort };
            item.Click += (_, _) => library.SelectedSort = option;
            menu.Items.Add(item);
        }

        menu.ShowAt(SortButton);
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
