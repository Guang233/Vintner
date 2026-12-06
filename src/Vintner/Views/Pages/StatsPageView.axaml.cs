using Avalonia.Controls;
using Avalonia.Input;
using Vintner.ViewModels.Pages;

namespace Vintner.Views.Pages;

public partial class StatsPageView : UserControl
{
    public StatsPageView()
    {
        InitializeComponent();
    }

    private void OnRankTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: RankRow row } && DataContext is StatsPageViewModel page)
        {
            page.OpenGameCommand.Execute(row);
        }
    }
}
