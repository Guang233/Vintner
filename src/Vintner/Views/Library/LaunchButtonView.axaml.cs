using Avalonia.Controls;
using Vintner.Localization;
using Vintner.ViewModels.Library;

namespace Vintner.Views.Library;

public partial class LaunchButtonView : UserControl
{
    public LaunchButtonView()
    {
        InitializeComponent();
        MenuButton.Click += (_, _) => ShowLaunchMenu();
    }

    // The chevron lists every launch item (the default one first) and the debug launch.
    private void ShowLaunchMenu()
    {
        if (DataContext is not GameDetailViewModel detail)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var profile in detail.Profiles.OrderByDescending(p => p.IsDefault))
        {
            menu.Items.Add(new MenuItem
            {
                Header = profile.DisplayName,
                Command = detail.LaunchProfileCommand,
                CommandParameter = profile,
            });
        }

        if (detail.CanDebugLaunch)
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            menu.Items.Add(new MenuItem
            {
                Header = Localizer.Instance["Launch.Debug"],
                Command = detail.DebugLaunchCommand,
                [ToolTip.TipProperty] = Localizer.Instance["Launch.Debug.Hint"],
            });
        }

        menu.ShowAt(MenuButton);
    }
}
