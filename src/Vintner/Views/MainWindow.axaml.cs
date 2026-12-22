using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

        PageHost.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) => UpdateControlsPlate(e.Source as ScrollViewer), handledEventsToo: true);
        PageHost.LayoutUpdated += (_, _) => UpdateControlsPlate(null);
        PageHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == ContentControl.ContentProperty)
            {
                // A page may come back scrolled as it was left.
                Dispatcher.UIThread.Post(() => UpdateControlsPlate(PageHost.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(IsBeneathControls)), DispatcherPriority.Background);
            }
        };

        Sidebar.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
            {
                CenterToasts();
            }
        };
        Pages.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                CenterToasts();
            }
        };

        UpdateMaximizeButton();
        Localizer.Instance.CultureChanged += (_, _) => UpdateMaximizeButton();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && MaximizeGlyph is not null)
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

    /// <summary>The viewer whose content was last seen scrolled beneath the window buttons.</summary>
    private ScrollViewer? _beneath;

    /// <summary>
    /// The window buttons float on the empty page header; once a page's content is scrolled up to
    /// them, they stand on a plate so they stay readable on any picture.
    /// </summary>
    /// <param name="scrolled">A viewer that may have come beneath them; null only checks the known one.</param>
    private void UpdateControlsPlate(ScrollViewer? scrolled)
    {
        if (scrolled is not null && IsBeneathControls(scrolled))
        {
            _beneath = scrolled;
        }
        else if (_beneath is not null && !IsBeneathControls(_beneath))
        {
            _beneath = null;
        }

        WindowControlsPlate.Classes.Set("Shown", _beneath is not null);
    }

    /// <summary>Keeps toasts centred on the page, right of the sidebar; the wizard has no sidebar.</summary>
    private void CenterToasts() => ToastArea.Margin = new Thickness(Pages.IsVisible ? Sidebar.Bounds.Right : 0, 0, 0, 0);

    private bool IsBeneathControls(ScrollViewer viewer) =>
        viewer is { Offset.Y: > 8, IsEffectivelyVisible: true }
        && viewer.TranslatePoint(new Point(viewer.Bounds.Width, 0), this) is { } corner
        && WindowControls.TranslatePoint(default, this) is { } controls
        && corner.X > controls.X && corner.Y < controls.Y + WindowControls.Bounds.Height;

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
        MaximizeGlyph.IsVisible = !maximized;
        RestoreGlyph.IsVisible = maximized;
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
