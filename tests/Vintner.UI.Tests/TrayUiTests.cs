using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Library;
using Vintner.Core.Settings;
using Vintner.Core.Tracking;
using Vintner.Services;
using Vintner.Services.Shell;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>The tray and running in the background (docs/06-ui-design.md §4.11).</summary>
public sealed class TrayUiTests
{
    private static async Task<(AppFixture App, MainWindow Window, BackgroundMode Background)> StartAsync(bool tray = true, bool asked = true)
    {
        var app = new AppFixture();
        app.Tray.Set(tray);
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Tray = s.Tray with { CloseAsked = asked } });
        app.InitializeAppearance();
        var window = new MainWindow { DataContext = app.Services.GetRequiredService<MainWindowViewModel>() };
        var background = app.Services.GetRequiredService<BackgroundMode>();
        background.Attach(window);
        window.Show();
        AppFixture.Pump();
        return (app, window, background);
    }

    [Fact]
    public Task The_packaged_icons_show_what_vintner_draws() => Ui.Run(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Vintner.slnx")))
        {
            root = root.Parent!;
        }

        Assert.Contains(Vintner.Services.AppIcon.Body, File.ReadAllText(Path.Combine(root.FullName, "packaging", "vintner.svg")), StringComparison.Ordinal);
        Assert.Contains(Vintner.Services.AppIcon.SmallBody, File.ReadAllText(Path.Combine(root.FullName, "packaging", "vintner-small.svg")), StringComparison.Ordinal);
        Directory.CreateDirectory(AppFixture.ScreenshotDirectory);
        Vintner.Services.AppIcon.Window.Save(Path.Combine(AppFixture.ScreenshotDirectory, "app-icon.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Vintner.Services.AppIcon.Tray.Save(Path.Combine(AppFixture.ScreenshotDirectory, "app-icon-tray.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Closing_the_window_keeps_Vintner_in_the_tray() => Ui.Run(async () =>
    {
        var (app, window, background) = await StartAsync();
        using var _ = app;
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        AppFixture.Pump();
        Assert.False(closed);
        Assert.False(window.IsVisible);
        Assert.True(background.IsInTray);

        // The icon (or a second start of Vintner) brings it back as it was.
        background.Show();
        AppFixture.Pump();
        Assert.True(window.IsVisible);
        Assert.False(background.IsInTray);

        // Turned off in the settings: closing quits.
        await app.ApplySettingsAsync(s => s with { Tray = s.Tray with { CloseToTray = false } });
        window.Close();
        AppFixture.Pump();
        Assert.True(closed);
    });

    [Fact]
    public Task The_first_close_asks_what_closing_should_do() => Ui.Run(async () =>
    {
        var (app, window, background) = await StartAsync(asked: false);
        using var _ = app;
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var dialogs = app.Services.GetRequiredService<DialogManager>();

        // Canceled: the window stays, and the question comes again.
        window.Close();
        AppFixture.Pump();
        var choice = Assert.IsType<CloseChoiceDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.True(window.IsVisible);
        Assert.Contains("让 Vintner 在后台继续运行？", AppFixture.VisibleTexts(window));
        AppFixture.SaveScreenshot(window, "tray-first-close-zh");
        choice.CancelCommand.Execute(null);
        AppFixture.Pump();
        Assert.True(window.IsVisible);
        Assert.False(app.Settings.Current.Tray.CloseAsked);

        // Kept in the tray: hidden now, and from then on without asking.
        window.Close();
        AppFixture.Pump();
        choice = Assert.IsType<CloseChoiceDialogViewModel>(Assert.Single(dialogs.Open).Content);
        await choice.KeepInTrayCommand.ExecuteAsync(null);
        AppFixture.Pump();
        Assert.True(background.IsInTray);
        Assert.True(app.Settings.Current.Tray is { CloseAsked: true, CloseToTray: true });
        background.Show();
        window.Close();
        AppFixture.Pump();
        Assert.Empty(dialogs.Open);
        Assert.True(background.IsInTray);
        Assert.False(closed);

        // Quit instead: turns keeping in the tray off, and quits.
        background.Show();
        await app.ApplySettingsAsync(s => s with { Tray = s.Tray with { CloseAsked = false } });
        window.Close();
        AppFixture.Pump();
        choice = Assert.IsType<CloseChoiceDialogViewModel>(Assert.Single(dialogs.Open).Content);
        await choice.QuitCommand.ExecuteAsync(null);
        AppFixture.Pump();
        Assert.True(closed);
        Assert.True(app.Settings.Current.Tray is { CloseAsked: true, CloseToTray: false });
    });

    [Fact]
    public Task Without_a_tray_closing_quits_but_asks_while_a_game_runs() => Ui.Run(async () =>
    {
        var (app, window, background) = await StartAsync(tray: false);
        using var _ = app;
        Assert.False(background.ClosesToTray);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        if (!OperatingSystem.IsLinux())
        {
            window.Close();
            Assert.True(closed);
            return;
        }

        var game = await app.AddScriptGameAsync("瑕疵棒魂", "sleep 3");
        var sessions = app.Services.GetRequiredService<GameSessionService>();
        await app.Services.GetRequiredService<GameActions>().LaunchAsync(game.Id, null);
        await AppFixture.WaitUntil(() => sessions.Active.Count == 1);

        window.Close();
        AppFixture.Pump();
        Assert.False(closed);
        var dialogs = app.Services.GetRequiredService<DialogManager>();
        var confirm = Assert.IsType<ConfirmDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.Equal("退出 Vintner？", confirm.Heading);
        Assert.Contains("“瑕疵棒魂”仍在运行", confirm.Message, StringComparison.Ordinal);
        AppFixture.SaveScreenshot(window, "tray-quit-confirm-zh");

        // Canceling keeps everything running.
        confirm.CancelCommand.Execute(null);
        AppFixture.Pump();
        Assert.False(closed);

        window.Close();
        AppFixture.Pump();
        confirm = Assert.IsType<ConfirmDialogViewModel>(Assert.Single(dialogs.Open).Content);
        await confirm.ConfirmCommand.ExecuteAsync(null);
        AppFixture.Pump();
        Assert.True(closed);

        // Quitting leaves the game running; its session is saved open, to be picked up again.
        await sessions.StopTrackingAsync();
        var open = await app.Services.GetRequiredService<Vintner.Core.Library.IPlaySessionRepository>().GetRunningAsync(TestContext.Current.CancellationToken);
        Assert.Equal(game.Id, Assert.Single(open).GameId);
    });

    [Fact]
    public Task The_window_comes_back_when_the_tray_goes_away() => Ui.Run(async () =>
    {
        var (app, window, background) = await StartAsync();
        using var _ = app;
        window.Close();
        AppFixture.Pump();
        Assert.False(window.IsVisible);

        app.Tray.Set(false);
        await AppFixture.WaitUntil(() => window.IsVisible);
        Assert.Equal(WindowState.Minimized, window.WindowState);
        Assert.False(background.ClosesToTray);
    });

    [Fact]
    public Task The_menu_lists_running_and_recently_played_games() => Ui.Run(async () =>
    {
        var (app, window, _) = await StartAsync();
        using var _app = app;
        var library = app.Services.GetRequiredService<LibraryService>();
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 7; i++)
        {
            var game = await app.AddScriptGameAsync($"Game_{i}", "sleep 30");
            game.SteamLastPlayedAt = now.AddDays(-i);
            game.IsHidden = i == 1;
            game.IsInstalled = i != 2;
            await library.UpdateAsync(game);
        }

        await app.AddScriptGameAsync("Never Played");
        var tray = app.Services.GetRequiredService<TrayService>();
        await tray.RebuildAsync();

        // Hidden and uninstalled games are left out, the newest come first, five at most.
        Assert.Equal(
            ["最近游玩", "Game_0", "Game_3", "Game_4", "Game_5", "Game_6", string.Empty, "打开 Vintner", "退出 Vintner"],
            tray.Entries.Select(e => e.Text));
        Assert.Equal(TrayEntryKind.Heading, tray.Entries[0].Kind);
        Assert.Equal("Vintner", tray.ToolTip);
        Assert.Equal("Game__0", TrayService.Label("Game_0"));

        if (OperatingSystem.IsLinux())
        {
            // Started from the menu: listed under "running" (not twice), named in the tooltip;
            // the window stays in the tray.
            window.Close();
            AppFixture.Pump();
            var sessions = app.Services.GetRequiredService<GameSessionService>();
            tray.Run(tray.Entries[1]);
            await AppFixture.WaitUntil(() => sessions.Active.Count == 1);
            await tray.RebuildAsync();
            Assert.Equal(["正在运行", "Game_0", string.Empty, "最近游玩"], tray.Entries.Take(4).Select(e => e.Text));
            Assert.Equal(TrayEntryKind.Running, tray.Entries[1].Kind);
            Assert.DoesNotContain(tray.Entries.Skip(2), e => e.Text == "Game_0");
            Assert.Equal("Vintner\n正在玩“Game_0”", tray.ToolTip);
            Assert.False(window.IsVisible);
            await sessions.StopAsync(tray.Entries[1].GameId);
        }
    });

    [Fact]
    public Task A_failed_start_from_the_tray_brings_the_window_back() => Ui.Run(async () =>
    {
        var (app, window, background) = await StartAsync();
        using var _ = app;
        var game = await app.AddScriptGameAsync("Broken Game");
        Directory.Delete(game.InstallDirectory, recursive: true);
        window.Close();
        AppFixture.Pump();
        Assert.True(background.IsInTray);

        // Problems from elsewhere (not started from the tray) wait in the hidden window.
        app.Services.GetRequiredService<UiShell>().Error("Background failure");
        AppFixture.Pump();
        Assert.False(window.IsVisible);

        var tray = app.Services.GetRequiredService<TrayService>();
        tray.Run(new TrayEntry(TrayEntryKind.Recent, game.Title, game.Id));
        await AppFixture.WaitUntil(() => window.IsVisible);
        Assert.Contains(app.Services.GetRequiredService<ToastManager>().Toasts, t => t.Kind == ToastKind.Error && t.Title != "Background failure");
    });

    [Fact]
    public Task The_setting_explains_what_closing_does() => Ui.Run(async () =>
    {
        var (app, window, _) = await StartAsync();
        using var _app = app;
        var main = (MainWindowViewModel)window.DataContext!;
        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();
        main.ActivePage = settings;
        settings.SelectedCategory = settings.Categories.First(c => (string)c.Value == "system");
        AppFixture.Pump();
        Assert.True(settings.CloseToTray);
        Assert.Contains("Vintner 留在托盘中，继续记录游玩时长、完成下载。从托盘图标打开窗口或退出。", AppFixture.VisibleTexts(window));
        AppFixture.SaveScreenshot(window, "settings-system-tray-zh");

        settings.CloseToTray = false;
        await AppFixture.WaitUntil(() => !app.Settings.Current.Tray.CloseToTray);

        // No tray on this desktop: the switch is off limits and says why.
        app.Tray.Set(false);
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Any(t => t.StartsWith("当前桌面没有系统托盘", StringComparison.Ordinal)));
        AppFixture.SaveScreenshot(window, "settings-system-no-tray-zh");
    });

    [Theory]
    [InlineData(WindowCloseReason.WindowClosing, true, true, true)]
    [InlineData(WindowCloseReason.WindowClosing, false, true, false)]
    [InlineData(WindowCloseReason.WindowClosing, true, false, false)]
    [InlineData(WindowCloseReason.OSShutdown, true, true, false)]
    [InlineData(WindowCloseReason.ApplicationShutdown, true, true, false)]
    public void Only_a_users_close_hides_the_window(WindowCloseReason reason, bool closeToTray, bool trayAvailable, bool hides) =>
        Assert.Equal(hides, BackgroundMode.HidesOnClose(new AppSettings { Tray = new TraySettings { CloseToTray = closeToTray } }, trayAvailable, reason));
}
