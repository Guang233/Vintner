using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.ViewModels;
using Vintner.ViewModels.Pages;
using Vintner.ViewModels.Tasks;
using Vintner.Views;
using Vintner.Views.Tasks;

namespace Vintner.UI.Tests;

public sealed class MainWindowTests
{
    private static MainWindow ShowMainWindow(AppFixture app)
    {
        var window = new MainWindow { DataContext = app.Services.GetRequiredService<MainWindowViewModel>() };
        window.Show();
        AppFixture.Pump();
        return window;
    }

    [Fact]
    public Task Escape_cancels_the_newest_dialog() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        var dialogs = app.Services.GetRequiredService<Vintner.Services.Shell.DialogManager>();
        var confirmed = false;
        dialogs.Show(d => new Vintner.ViewModels.Dialogs.ConfirmDialogViewModel(d, "First", "Below", "OK", _ => { confirmed = true; return Task.CompletedTask; }));
        dialogs.Show(d => new Vintner.ViewModels.Dialogs.ConfirmDialogViewModel(d, "Second", "On top", "OK", _ => { confirmed = true; return Task.CompletedTask; }));
        AppFixture.Pump();
        Assert.Contains("Second", AppFixture.VisibleTexts(window));
        Assert.DoesNotContain("First", AppFixture.VisibleTexts(window));

        window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
        AppFixture.Pump();
        Assert.Single(dialogs.Open);
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("First"));
        Assert.False(confirmed);
    });

    [Fact]
    public Task Light_theme_and_japanese_are_applied() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with
        {
            Language = "ja",
            Appearance = s.Appearance with { Theme = ThemeMode.Light, Accent = AccentMode.Brand },
        });
        app.InitializeAppearance();

        var window = ShowMainWindow(app);
        AppFixture.SaveScreenshot(window, "main-light-ja");

        Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
        Assert.Contains("ライブラリは空です", AppFixture.VisibleTexts(window));
    });

    [Fact]
    public Task Dark_theme_and_simplified_chinese_are_applied() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with
        {
            Language = "zh-Hans",
            Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand },
        });
        app.InitializeAppearance();

        var window = ShowMainWindow(app);
        AppFixture.SaveScreenshot(window, "main-dark-zh");

        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        Assert.Contains("还没有游戏", AppFixture.VisibleTexts(window));
    });

    [Fact]
    public Task Sidebar_navigates_and_collapses_to_icons() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with
        {
            Language = "zh-Hans",
            Appearance = s.Appearance with { Theme = ThemeMode.Light, Accent = AccentMode.Brand },
        });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        var vm = (MainWindowViewModel)window.DataContext!;

        // The last page (settings) sits at the bottom of the sidebar island.
        var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Classes.Contains("Sidebar"));
        var settingsItem = (Control)sidebar.ContainerFromIndex(vm.Pages.Count - 1)!;
        var island = window.GetVisualDescendants().OfType<Vintner.Controls.Island>().Single(i => i.Name == "Sidebar");
        Assert.True(settingsItem.TranslatePoint(default, island)!.Value.Y > island.Bounds.Height - 80);

        sidebar.SelectedIndex = vm.Pages.Count - 1;
        AppFixture.Pump();
        Assert.IsType<SettingsPageViewModel>(vm.ActivePage);
        Assert.Contains(window.GetVisualDescendants(), v => v is Vintner.Views.Pages.SettingsPageView);
        AppFixture.SaveScreenshot(window, "shell-settings-light-zh");

        vm.ToggleSidebarCommand.Execute(null);
        await Task.Delay(800, TestContext.Current.CancellationToken); // smooth spring, about 660 ms
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        AppFixture.Pump();
        Assert.Equal(60, island.Bounds.Width);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("SidebarLabel") && t.IsEffectivelyVisible);
        AppFixture.SaveScreenshot(window, "shell-collapsed-light-zh");

        // The choice is saved; a narrow window collapses the sidebar whatever was chosen.
        await AppFixture.WaitUntil(() => app.Settings.Current.Appearance.SidebarCollapsed);
        vm.ToggleSidebarCommand.Execute(null);
        Assert.False(vm.IsSidebarCollapsed);
        window.Width = 900;
        AppFixture.Pump();
        Assert.True(vm.IsNarrow);
        Assert.True(vm.IsSidebarCollapsed);
        vm.ToggleSidebarCommand.Execute(null);
        Assert.False(vm.IsSidebarCollapsed);
        await AppFixture.WaitUntil(() => !app.Settings.Current.Appearance.SidebarCollapsed);
        window.Width = 1280;
        AppFixture.Pump();
        Assert.False(vm.IsNarrow);
        Assert.False(vm.IsSidebarCollapsed);
    });

    [Fact]
    public Task Language_switches_at_runtime() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "en" });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        Assert.Contains("Your library is empty", AppFixture.VisibleTexts(window));

        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });

        var texts = AppFixture.VisibleTexts(window).ToList();
        Assert.Contains("还没有游戏", texts);
        AppFixture.SaveScreenshot(window, "library-empty-zh");
        Assert.DoesNotContain("Your library is empty", texts);
    });

    [Fact]
    public Task Theme_switches_at_runtime() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Appearance = s.Appearance with { Theme = ThemeMode.Dark } });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);

        await app.ApplySettingsAsync(s => s with { Appearance = s.Appearance with { Theme = ThemeMode.Light } });

        Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
    });

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public Task Window_controls_switch_between_maximize_and_restore(ThemeMode theme) => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = theme } });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        var maximize = window.FindControl<Button>("MaximizeButton")!;
        var close = window.FindControl<Button>("CloseButton")!;
        Control Glyph(string name) => window.FindControl<Control>(name)!;
        Assert.True(Glyph("MaximizeGlyph").IsVisible);
        Assert.False(Glyph("RestoreGlyph").IsVisible);
        Assert.Equal("最大化", ToolTip.GetTip(maximize));

        // The close button turns red under the pointer, its cross white.
        ((Avalonia.Controls.IPseudoClasses)close.Classes).Set(":pointerover", true);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, $"window-controls-{theme.ToString().ToLowerInvariant()}");
        ((Avalonia.Controls.IPseudoClasses)close.Classes).Set(":pointerover", false);

        window.WindowState = WindowState.Maximized;
        AppFixture.Pump();
        Assert.False(Glyph("MaximizeGlyph").IsVisible);
        Assert.True(Glyph("RestoreGlyph").IsVisible);
        Assert.Equal("还原", ToolTip.GetTip(maximize));
        AppFixture.SaveScreenshot(window, $"window-controls-maximized-{theme.ToString().ToLowerInvariant()}");
    });

    [Fact]
    public Task Launch_options_are_saved_while_typing_unless_a_quote_is_open() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        ShowMainWindow(app);
        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();

        settings.GlobalExtraArguments = "-windowed";
        await AppFixture.WaitUntil(() => app.Settings.Current.Launch.ExtraArguments == "-windowed");

        settings.GlobalExtraArguments = "-windowed \"-title";
        AppFixture.Pump();
        Assert.NotNull(settings.LaunchError);
        Assert.Equal("-windowed", app.Settings.Current.Launch.ExtraArguments);

        settings.GlobalExtraArguments = "-windowed \"-title\"";
        await AppFixture.WaitUntil(() => app.Settings.Current.Launch.ExtraArguments == "-windowed \"-title\"");
        Assert.Null(settings.LaunchError);
        Assert.Equal("-windowed \"-title\"", settings.GlobalExtraArguments);
    });

    [Fact]
    public Task Settings_page_renders() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Light } });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        var vm = (MainWindowViewModel)window.DataContext!;

        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();
        vm.ActivePage = settings;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-light-zh");

        settings.ShowCategory("launch");
        AppFixture.Pump();
        window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "存档").BringIntoView(new Rect(0, 0, 10, 300));
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-saves-light-zh");
        Assert.Contains("外观", AppFixture.VisibleTexts(window));
        Assert.DoesNotContain("数据目录", AppFixture.VisibleTexts(window));

        // One category at a time.
        settings.ShowCategory("about");
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-about-light-zh");
        await settings.CopySystemInfoCommand.ExecuteAsync(null);
        window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "DiscUtils").BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-about-credits-light-zh");
        AppFixture.Pump();
        Assert.Contains("数据目录", AppFixture.VisibleTexts(window));
        settings.ShowCategory("network");
        settings.SelectedProxyMode = settings.ProxyModes[^1];
        settings.ProxyAddress = "127.0.0.1";
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-network");
        Assert.False(settings.TestConnectionCommand.CanExecute(null));
        settings.ProxyAddress = "127.0.0.1:7890";
        await AppFixture.WaitUntil(() => app.Settings.Current.Network.ProxyAddress == "127.0.0.1:7890");
        Assert.True(settings.TestConnectionCommand.CanExecute(null));
        settings.SelectedProxyMode = settings.ProxyModes[0];
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-network-system");
        settings.ShowCategory("credentials");
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-credentials-light-zh");
    });

    [Fact]
    public Task Task_panel_shows_running_and_failed_tasks() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark } });
        app.InitializeAppearance();
        var queue = app.Services.GetRequiredService<ITaskQueue>();
        var panelVm = app.Services.GetRequiredService<TaskPanelViewModel>();
        var gate = new TaskCompletionSource();

        queue.Enqueue(new BackgroundTaskRequest
        {
            Title = Core.Localization.LocalizableText.Of("Task.Demo.Title"),
            Work = async ctx =>
            {
                ctx.ReportProgress(0.4, Core.Localization.LocalizableText.Of("Task.Demo.Step", ("current", 4), ("total", 10)));
                await gate.Task;
            },
        });
        var failing = queue.Enqueue(new BackgroundTaskRequest
        {
            Title = Core.Localization.LocalizableText.Of("Task.DemoFailing.Title"),
            Work = _ => throw new InvalidOperationException("Intentional failure"),
        });
        await failing.Completion;
        await WaitUntil(() => panelVm.Items.Count == 2 && panelVm.Items.Any(i => i.IsRunning) && panelVm.Items.Any(i => i.IsFailed));

        // As in the flyout: the panel on an island over the window background.
        var window = new Window
        {
            Width = 480,
            Height = 420,
            Background = Avalonia.Application.Current!.TryFindResource("VtBgApp", Avalonia.Styling.ThemeVariant.Dark, out var bg) ? (Avalonia.Media.IBrush?)bg : null,
            Content = new Vintner.Controls.Island
            {
                Margin = new Avalonia.Thickness(24),
                Padding = new Avalonia.Thickness(16),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Content = new TaskPanelView { DataContext = panelVm },
            },
        };
        window.Show();
        AppFixture.SaveScreenshot(window, "task-panel-dark-zh");

        Assert.Equal(1, panelVm.ActiveCount);
        var texts = AppFixture.VisibleTexts(window).ToList();
        Assert.Contains("演示任务", texts);
        Assert.Contains("第 4 步，共 10 步", texts);
        Assert.Contains("失败", texts);

        gate.SetResult();
    });

    [Fact]
    public Task Task_log_expands_inside_the_flyout() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Light } });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        var queue = app.Services.GetRequiredService<ITaskQueue>();
        var failing = queue.Enqueue(new BackgroundTaskRequest
        {
            Title = Core.Localization.LocalizableText.Of("Task.DemoFailing.Title"),
            Work = ctx =>
            {
                for (var line = 1; line <= 30; line++)
                {
                    ctx.Log($"Step {line} of 30");
                }

                throw new InvalidOperationException("Intentional failure");
            },
        });
        await failing.Completion;
        AppFixture.Pump();

        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is Flyout);
        var flyout = (Flyout)button.Flyout!;
        flyout.ShowAt(button);
        AppFixture.Pump();
        var panel = (TaskPanelView)flyout.Content!;
        var popup = TopLevel.GetTopLevel(panel)!;
        var expander = panel.GetVisualDescendants().OfType<Expander>().First(e => e.IsVisible);
        expander.IsExpanded = true;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(popup, "task-log-light-zh");

        // The log fits in the flyout; where it continues, it fades out instead of being cut off.
        var log = expander.GetVisualDescendants().OfType<ScrollViewer>().First();
        var bottom = log.TranslatePoint(new Point(0, log.Bounds.Height), popup)!.Value.Y;
        Assert.True(bottom <= popup.ClientSize.Height, $"log ends at {bottom}, popup is {popup.ClientSize.Height}");
        Assert.True(log.Extent.Height > log.Viewport.Height);
        var viewport = log.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First();
        Assert.NotNull(viewport.OpacityMask);
        flyout.Hide();
    });

    [Fact]
    public Task Clearing_finished_tasks_keeps_the_flyout_whole() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Light } });
        app.InitializeAppearance();
        var window = ShowMainWindow(app);
        var queue = app.Services.GetRequiredService<ITaskQueue>();
        var panelVm = app.Services.GetRequiredService<TaskPanelViewModel>();
        await queue.Enqueue(new BackgroundTaskRequest { Title = Core.Localization.LocalizableText.Of("Task.Demo.Title"), Work = _ => Task.CompletedTask }).Completion;
        await WaitUntil(() => panelVm.HasFinished);

        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is Flyout);
        var flyout = (Flyout)button.Flyout!;
        flyout.ShowAt(button);
        AppFixture.Pump();
        var panel = (TaskPanelView)flyout.Content!;
        var popup = TopLevel.GetTopLevel(panel)!;
        var clear = panel.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Command == panelVm.ClearFinishedCommand);
        AssertNotClipped(clear, "the clear button");
        AppFixture.SaveScreenshot(popup, "task-clear-before-light-zh");

        clear.Command!.Execute(null);
        AppFixture.Pump();
        await Task.Delay(400, TestContext.Current.CancellationToken);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(popup, "task-clear-after-light-zh");
        Assert.True(panelVm.IsEmpty);
        var empty = panel.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == "没有后台任务");
        AssertNotClipped(empty, "the empty state");
        flyout.Hide();

        // Every scroll viewer around the control shows all of it.
        static void AssertNotClipped(Visual visual, string what)
        {
            foreach (var viewport in visual.GetVisualAncestors().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>())
            {
                var rect = new Rect(visual.TranslatePoint(default, viewport)!.Value, visual.Bounds.Size);
                Assert.True(new Rect(viewport.Bounds.Size).Contains(rect), $"{what} at {rect} is cut by a scroll viewer of {viewport.Bounds.Size}");
            }
        }
    });

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not met.");
            }

            AppFixture.Pump();
            await Task.Delay(20);
        }
    }
}
