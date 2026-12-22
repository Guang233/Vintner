using Avalonia.Controls;

namespace Vintner.Views;

public partial class OnboardingView : UserControl
{
    /// <summary>The room every step gets: what the tallest usual one (the welcome with its languages) needs.</summary>
    public const double StepHeight = 356;

    public OnboardingView()
    {
        InitializeComponent();
    }
}
