using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Net;
using Vintner.Core.Settings;
using Vintner.Core.Updates;
using Vintner.Services.Shell;
using Vintner.ViewModels;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

public sealed class UpdateUiTests
{
    private sealed class FakeReleases : IReleaseClient
    {
        public List<ReleaseInfo> Releases { get; } = [new() { Tag = "v0.1.1", IsPrerelease = true }];

        public bool Offline { get; set; }

        public int Asked { get; private set; }

        public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(string repository, CancellationToken cancellationToken = default)
        {
            Asked++;
            return Offline ? throw new HttpRequestException("offline") : Task.FromResult<IReadOnlyList<ReleaseInfo>>([.. Releases]);
        }

        public Task<IReadOnlyList<ReleaseInfo>> GetSavedReleasesAsync(string repository, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReleaseInfo>>([.. Releases]);
    }

    [Fact]
    public Task A_new_version_is_announced_once_and_shown_on_the_about_page() => Ui.Run(async () =>
    {
        var releases = new FakeReleases();
        using var app = new AppFixture(services => services.AddSingleton<IReleaseClient>(releases));
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        app.Services.GetRequiredService<UpdateService>().CurrentVersion = "0.1.1";
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();
        var updates = settings.Updates;
        var toasts = app.Services.GetRequiredService<ToastManager>();
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 800 };

        // Offline, on its own: silent. Asked by the user: says so.
        releases.Offline = true;
        await updates.LookAsync(window);
        await updates.LookAsync(window);
        Assert.Equal(1, releases.Asked); // not again right away
        Assert.Equal("还没有检查过", updates.Status);
        await updates.CheckCommand.ExecuteAsync(null);
        Assert.StartsWith("检查失败：无法连接 GitHub", updates.Status, StringComparison.Ordinal);
        Assert.Null(app.Settings.Current.Updates.LastCheckedAt);

        releases.Offline = false;
        await updates.CheckCommand.ExecuteAsync(null);
        Assert.StartsWith("已是最新版本，上次检查：", updates.Status, StringComparison.Ordinal);
        Assert.Empty(toasts.Toasts);
        window.Show();
        settings.ShowCategory("about");
        main.ActivePage = settings;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "about-up-to-date-dark-zh");
        main.ActivePage = main.Pages[0];

        releases.Releases.Insert(0, new() { Tag = "v0.1.2", IsPrerelease = true, PublishedAt = DateTimeOffset.UtcNow, Notes = "Text\n\n---\n\n## 中文说明\n\n- 画面放大\n- 检查更新" });
        var asked = releases.Asked;
        window.Hide();
        await updates.LookAsync(window); // once a day: the saved answer
        Assert.Equal(asked, releases.Asked);
        Assert.True(updates.HasUpdate);
        Assert.Empty(toasts.Toasts); // nobody would see it
        window.Show();
        await updates.LookAsync(window);
        await updates.LookAsync(window);
        var toast = Assert.Single(toasts.Toasts);
        Assert.Equal("Vintner 0.1.2 可以更新了", toast.Title);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "update-toast-dark-zh");

        toast.RunCommand.Execute(toast.PrimaryAction);
        Assert.Same(settings, main.ActivePage);
        Assert.Equal("• 画面放大\n• 检查更新", updates.Notes);
        AppFixture.Pump();
        Assert.Contains("前往下载", AppFixture.VisibleTexts(window));
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.Expander>()
            .Single(e => e.IsEffectivelyVisible && e.DataContext == updates).IsExpanded = true;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "about-update-dark-zh");

        updates.CheckAutomatically = false;
        await AppFixture.WaitUntil(() => !app.Settings.Current.Updates.CheckAutomatically);
        Assert.False(app.Services.GetRequiredService<UpdateService>().IsDue);
        window.Close();
    });
}
