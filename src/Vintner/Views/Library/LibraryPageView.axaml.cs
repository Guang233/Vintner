using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Vintner.Animation;
using Vintner.ViewModels.Library;

namespace Vintner.Views.Library;

public partial class LibraryPageView : UserControl
{
    /// <summary>Cards prepared before this moment are dealt in; later ones (scrolling) just appear.</summary>
    private DateTime _dealUntil;
    private LibraryPageViewModel? _library;

    public LibraryPageView()
    {
        InitializeComponent();
        SortButton.Click += (_, _) => ShowSortMenu();
        GridRepeater.ElementPrepared += (_, e) => Deal(e.Element, e.Index, Moves.CardDeal, Moves.CardStagger);
        ListRepeater.ElementPrepared += (_, e) => Deal(e.Element, e.Index, Moves.RowDeal, Moves.RowStagger);
        DataContextChanged += (_, _) => Attach(DataContext as LibraryPageViewModel);
    }

    private void Attach(LibraryPageViewModel? library)
    {
        if (_library is not null)
        {
            _library.Dealt -= OnDealt;
            _library.PropertyChanged -= OnLibraryChanged;
        }

        _library = library;
        if (library is not null)
        {
            library.Dealt += OnDealt;
            library.PropertyChanged += OnLibraryChanged;
        }
    }

    // The next round of prepared elements (the new filter's games) is dealt in.
    private void OnDealt(object? sender, EventArgs e)
    {
        _dealUntil = DateTime.UtcNow + TimeSpan.FromMilliseconds(450);
    }

    private void Deal(Control element, int index, Entrance move, TimeSpan step)
    {
        if (DateTime.UtcNow < _dealUntil)
        {
            Choreo.Enter(element, move, Choreo.Stagger(index, step, max: 14));
        }
        else
        {
            // A recycled element may still carry a dealt state; scrolling shows it as is.
            element.Transitions = null;
            element.Opacity = 1;
            element.RenderTransform = null;
        }
    }

    // Opening a game brings its page forward; going back settles the library into place.
    private void OnLibraryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryPageViewModel.HasDetail) || _library is null || !IsLoaded)
        {
            return;
        }

        if (_library.HasDetail)
        {
            Choreo.Enter(DetailHost, Moves.DetailOpen);
        }
        else
        {
            Choreo.Enter(LibraryRoot, Moves.LibraryReturn);
        }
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
