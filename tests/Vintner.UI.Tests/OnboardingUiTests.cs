using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Net;
using Vintner.Core.Settings;
using Vintner.Tests.Common;
using Vintner.ViewModels;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>The first-run wizard.</summary>
public sealed class OnboardingUiTests
{
    private sealed class FakeReleases : IReleaseClient
    {
        public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(string repository, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReleaseInfo>>(
            [
                new ReleaseInfo { Tag = "GE-Proton10-34", PublishedAt = DateTimeOffset.UtcNow.AddDays(-3) },
                new ReleaseInfo { Tag = "GE-Proton10-33", PublishedAt = DateTimeOffset.UtcNow.AddDays(-20) },
            ]);
    }

    [Fact]
    public Task New_user_walks_through_the_wizard() => Ui.Run(async () =>
    {
        using var app = new AppFixture(services => services.AddSingleton<IReleaseClient>(new FakeReleases()), onboarding: true);
        var steam = new FakeSteam(Path.Combine(app.Root, "steam"));
        steam.AddAccount(42, "Player");
        steam.AddApp(504230, "Celeste");
        steam.AddApp(367520, "Hollow Knight");
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();

        await AppFixture.WaitUntil(() => main.HasOnboarding);
        var wizard = main.Onboarding!;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "onboarding-welcome-dark-zh");
        double ButtonLine() => window.GetVisualDescendants().OfType<Button>().First(b => b.Command == wizard.NextCommand).TranslatePoint(default, window)!.Value.Y;
        var line = ButtonLine();
        Assert.Contains("欢迎使用 Vintner", AppFixture.VisibleTexts(window));

        wizard.NextCommand.Execute(null);
        Assert.True(wizard.IsAppearance);
        wizard.NextCommand.Execute(null);
        Assert.True(wizard.IsSteam);
        await AppFixture.WaitUntil(() => wizard.Steam.NotImportedCount == 2);
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("找到 2 款尚未加入游戏库的已安装游戏。"));
        AppFixture.SaveScreenshot(window, "onboarding-steam-dark-zh");
        Assert.Equal(line, ButtonLine(), 1.0); // the buttons stay where they are from step to step
        await wizard.Steam.ImportAllCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => wizard.Steam.ImportedCount == 2);

        wizard.NextCommand.Execute(null);
        if (OperatingSystem.IsLinux())
        {
            Assert.True(wizard.IsRuntime);
            await AppFixture.WaitUntil(() => wizard.LatestVersion is not null);
            AppFixture.Pump();
            AppFixture.SaveScreenshot(window, "onboarding-runtime-dark-zh");
            Assert.Equal("GE-Proton10-34", wizard.LatestVersion);
            Assert.True(wizard.ShowDownload);
            Assert.Contains("没有找到 CJK 字体。", AppFixture.VisibleTexts(window));
            wizard.NextCommand.Execute(null);
        }

        Assert.True(wizard.IsMetadata);
        wizard.NextCommand.Execute(null);
        Assert.True(wizard.IsDone);
        Assert.True(wizard.IsLast);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "onboarding-done-dark-zh");

        await wizard.FinishCommand.ExecuteAsync(null);
        Assert.False(main.HasOnboarding);
        Assert.True(app.Settings.Current.OnboardingCompleted);
        Assert.IsType<Vintner.ViewModels.Library.LibraryPageViewModel>(main.ActivePage);

        // The developer page shows it again, from the start.
        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();
        main.ActivePage = settings;
        settings.SelectedCategory = settings.Categories.FirstOrDefault(c => c.Value is "developer") ?? settings.SelectedCategory;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-developer-dark-zh");
        settings.ShowCategory("about");
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-about-dark-zh");
        settings.ShowOnboardingCommand.Execute(null);
        Assert.True(main.HasOnboarding);
        Assert.True(wizard.IsWelcome);
        await wizard.SkipCommand.ExecuteAsync(null);
        Assert.False(main.HasOnboarding);
    });

    [Fact]
    public Task Skipping_to_credentials_opens_settings() => Ui.Run(async () =>
    {
        using var app = new AppFixture(onboarding: true);
        await app.ApplySettingsAsync(s => s with { Language = "en" });
        app.InitializeAppearance();
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        await AppFixture.WaitUntil(() => main.HasOnboarding);

        await main.Onboarding!.FillInCredentialsCommand.ExecuteAsync(null);

        Assert.False(main.HasOnboarding);
        Assert.IsType<SettingsPageViewModel>(main.ActivePage);
        Assert.True(app.Settings.Current.OnboardingCompleted);
    });

    [Fact]
    public Task Existing_users_with_games_do_not_see_the_wizard() => Ui.Run(async () =>
    {
        using var app = new AppFixture(onboarding: true);
        await app.AddScriptGameAsync("Already Here");
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();

        await AppFixture.WaitUntil(() => app.Settings.Current.OnboardingCompleted);
        Assert.False(main.HasOnboarding);
    });
}
