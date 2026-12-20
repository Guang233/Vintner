using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Material.Icons;
using Vintner.Localization;
using Vintner.ViewModels;

namespace Vintner.Views;

/// <summary>
/// The main window draws its own frame: drag areas move the window, the window buttons act on
/// it, and on Linux (no system frame) thin grips along the edges resize it.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Icon = new WindowIcon(Services.AppIcon.Window);

        foreach (var area in new[] { BrandDragArea, ContentDragArea, OnboardingDragArea })
        {
            WindowDecorationProperties.SetElementRole(area, WindowDecorationsElementRole.TitleBar);
            area.PointerPressed += OnDragAreaPressed;
            area.DoubleTapped += (_, _) => ToggleMaximized();
        }

        WindowDecorationProperties.SetElementRole(MinimizeButton, WindowDecorationsElementRole.MinimizeButton);
        WindowDecorationProperties.SetElementRole(MaximizeButton, WindowDecorationsElementRole.MaximizeButton);
        WindowDecorationProperties.SetElementRole(CloseButton, WindowDecorationsElementRole.CloseButton);
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => ToggleMaximized();
        CloseButton.Click += (_, _) => Close();

        ResizeGrips.IsVisible = WindowDecorations == WindowDecorations.None;
        foreach (var grip in ResizeGrips.Children)
        {
            grip.PointerPressed += OnGripPressed;
        }

        UpdateMaximizeButton();
        Localizer.Instance.CultureChanged += (_, _) => UpdateMaximizeButton();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && MaximizeIcon is not null)
        {
            UpdateMaximizeButton();
        }
        else if (change.Property == WindowDecorationsProperty && ResizeGrips is not null)
        {
            ResizeGrips.IsVisible = WindowDecorations == WindowDecorations.None;
        }
        else if (change.Property == ClientSizeProperty || change.Property == DataContextProperty)
        {
            UpdateNarrow();
        }
    }

    // Narrow windows collapse the sidebar to icons (the user's own choice is kept for later).
    private void UpdateNarrow()
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.IsNarrow = ClientSize.Width < MainWindowViewModel.NarrowWidth;
        }
    }

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void UpdateMaximizeButton()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaximizeIcon.Kind = maximized ? MaterialIconKind.WindowRestore : MaterialIconKind.WindowMaximize;
        ToolTip.SetTip(MaximizeButton, Localizer.Instance[maximized ? "Shell.Restore" : "Shell.Maximize"]);
    }

    private void OnDragAreaPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1 && WindowState != WindowState.FullScreen)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { Tag: string edge } || WindowState != WindowState.Normal || !CanResize ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        BeginResizeDrag(Enum.Parse<WindowEdge>(edge), e);
        e.Handled = true;
    }
}
