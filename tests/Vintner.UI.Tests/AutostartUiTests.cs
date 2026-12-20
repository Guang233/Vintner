using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Services.Shell;
using Vintner.ViewModels;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

public sealed class AutostartUiTests
{
    [Fact]
    public Task The_switch_shows_and_changes_what_the_system_has() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var (window, main) = ShowSystemSettings(app);
        var toggle = Toggle(window);
        Assert.False(toggle.IsChecked);

        toggle.IsChecked = true;
        Assert.True(app.Autostart.IsEnabled);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-system-zh");

        // Turned off elsewhere, e.g. in Task Manager: the page shows it the next time it opens.
        app.Autostart.IsEnabled = false;
        var settings = main.ActivePage;
        main.ActivePage = main.Pages[0];
        main.ActivePage = settings;
        AppFixture.Pump();
        Assert.False(Toggle(window).IsChecked);
        window.Close();
    });

    [Fact]
    public Task The_switch_goes_back_when_the_system_refuses() => Ui.Run(() =>
    {
        using var app = new AppFixture();
        app.InitializeAppearance();
        var (window, _) = ShowSystemSettings(app);
        app.Autostart.Failure = new UnauthorizedAccessException("Blocked by policy");

        var toggle = Toggle(window);
        toggle.IsChecked = true;
        AppFixture.Pump();

        Assert.False(toggle.IsChecked);
        Assert.Equal(ToastKind.Error, Assert.Single(app.Services.GetRequiredService<ToastManager>().Toasts).Kind);
        window.Close();
        return Task.CompletedTask;
    });

    private static (MainWindow Window, MainWindowViewModel Main) ShowSystemSettings(AppFixture app)
    {
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();
        settings.ShowCategory("system");
        main.ActivePage = settings;
        AppFixture.Pump();
        return (window, main);
    }

    // The first switch of the system section.
    private static ToggleSwitch Toggle(MainWindow window) =>
        window.GetVisualDescendants().OfType<ToggleSwitch>().First(t => t.IsEffectivelyVisible);
}
