using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Settings;
using Vintner.Tests.Common;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Steam page: listing a (fake) Steam library, importing, and Steam games in the library.</summary>
public sealed class SteamUiTests
{
    private static readonly DateTimeOffset LastWeek = DateTimeOffset.UtcNow.AddDays(-7);

    internal static FakeSteam CreateSteam(AppFixture app)
    {
        var steam = new FakeSteam(Path.Combine(app.Root, "steam"));
        steam.AddAccount(42, "Player");
        steam.WriteAppInfo(
        [
            (504230, "Game", "Celeste", null),
            (2052410, "Game", "WITCH ON THE HOLY NIGHT", new Dictionary<string, string> { ["schinese"] = "魔法使之夜" }),
            (365670, "Application", "Blender", null),
            (1493710, "Tool", "Proton Experimental", null),
        ]);
        var library = steam.AddLibrary(Path.Combine(app.Root, "SteamLibrary"));
        steam.AddApp(504230, "Celeste");
        steam.AddApp(2052410, "WITCH ON THE HOLY NIGHT", library);
        steam.AddApp(365670, "Blender", library);
        steam.AddApp(1493710, "Proton Experimental");
        steam.SetPlaytime(42, 504230, 514, LastWeek);
        steam.SetPlaytime(42, 2052410, 2039, LastWeek.AddDays(-3));

        Avalonia.Media.Color C(string hex) => Avalonia.Media.Color.Parse(hex);
        void Art(string relative, string from, string to, int w, int h) =>
            File.Copy(app.MakeImage(Path.GetFileNameWithoutExtension(relative) + relative.Length, w, h, C(from), C(to)), steam.AddArtwork(relative), overwrite: true);
        Art("504230/a/library_600x900.jpg", "#2b5876", "#4e4376", 300, 450);
        Art("504230/b/library_hero.jpg", "#141e30", "#243b55", 1920, 620);
        Art("2052410/library_600x900_schinese.jpg", "#8e2de2", "#4a00e0", 300, 450);
        Art("365670_library_600x900.jpg", "#f12711", "#f5af19", 300, 450);
        return steam;
    }

    [Fact]
    public Task Steam_page_lists_and_imports_games() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        CreateSteam(app);
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand } });
        app.InitializeAppearance();

        // Synced with the UI language at startup (AppHost.StartMetadataAsync).
        app.Services.GetRequiredService<Vintner.Core.Metadata.MetadataOptions>().Language = "zh-Hans";
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();

        var page = app.Services.GetRequiredService<SteamPageViewModel>();
        main.ActivePage = page;
        await AppFixture.WaitUntil(() => page.Apps.Count == 2 && page.Apps.All(a => a.Thumbnail is not null));
        AppFixture.SaveScreenshot(window, "steam-page-dark-zh");
        Assert.Equal(["Celeste", "魔法使之夜"], page.Apps.Select(a => a.Title).Order(StringComparer.Ordinal));
        Assert.Contains("导入全部游戏", AppFixture.VisibleTexts(window));

        // Ticking a row turns the bar into "import selected"; the filter hides what is not imported yet.
        page.Apps[0].IsSelected = true;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "steam-selected-dark-zh");
        Assert.Contains("已选择 1 个游戏", AppFixture.VisibleTexts(window));
        Assert.Contains("导入所选", AppFixture.VisibleTexts(window));

        // A toast stands above the import bar, on the same centre line.
        var toasts = app.Services.GetRequiredService<Vintner.Services.Shell.ToastManager>();
        toasts.Show(Vintner.Services.Shell.ToastKind.Info, "提示", null, [], TimeSpan.FromMinutes(1));
        Avalonia.Rect Area(Avalonia.Visual v) => new(v.TranslatePoint(default, window)!.Value, v.Bounds.Size);
        var bar = window.GetVisualDescendantsOfType<Avalonia.Controls.Border>().Single(b => b.IsEffectivelyVisible && b.Classes.Contains("ActionBar"));
        await AppFixture.WaitUntil(() =>
        {
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var card = window.GetVisualDescendantsOfType<Vintner.Views.Shell.ToastView>().SingleOrDefault();
            return card is { Opacity: 1 } && Area(card).Bottom <= Area(bar).Top && Math.Abs(Area(card).Center.X - Area(bar).Center.X) < 1.5;
        });
        AppFixture.SaveScreenshot(window, "steam-toast-dark-zh");
        toasts.Toasts.Clear();

        // Select all, then the same button selects none.
        page.SelectAllCommand.Execute(null);
        AppFixture.Pump();
        Assert.All(page.Apps, a => Assert.True(a.IsSelected));
        Assert.Contains("全不选", AppFixture.VisibleTexts(window));
        page.SelectAllCommand.Execute(null);
        AppFixture.Pump();
        Assert.Equal(0, page.SelectedCount);
        Assert.Contains("全选", AppFixture.VisibleTexts(window));
        page.Apps[0].IsSelected = true;
        page.Apps[0].IsSelected = false;
        page.ImportFilter = 2;
        Assert.Empty(page.Apps);
        page.ImportFilter = 0;

        page.ShowOther = true;
        AppFixture.Pump();
        Assert.Equal(3, page.Apps.Count);
        Assert.Contains("应用", AppFixture.VisibleTexts(window));

        await page.ImportAllCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => page.ImportedCount == 2);
        Assert.False(page.Apps.Single(a => a.Title == "Blender").IsImported);

        var games = await app.Services.GetRequiredService<LibraryService>().GetAllAsync();
        Assert.All(games, g => Assert.Equal(GameKind.Steam, g.Kind));
        Assert.Equal(514, games.Single(g => g.SteamAppId == 504230).SteamPlaytimeMinutes);

        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        main.ActivePage = library;
        await AppFixture.WaitUntil(() => library.Visible.Count == 2 && library.Visible.All(v => v.HasCoverImage));
        AppFixture.SaveScreenshot(window, "library-steam-dark-zh");
        var celeste = library.Visible.Single(v => v.Title == "Celeste");
        Assert.Equal("8 小时 34 分钟", celeste.PlaytimeText);
        Assert.True(celeste.CanLaunch);

        celeste.ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.HasHeroImage == true);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-steam-dark-zh");
        Assert.True(library.Detail!.IsSteam);
        Assert.False(library.Detail.HasRuntime);
        Assert.Contains("在 Steam 中打开", AppFixture.VisibleTexts(window));
        var tabs = window.GetVisualDescendantsOfType<TabControl>().Single();
        Assert.False(((TabItem)tabs.Items[2]!).IsVisible);
    });

    [Fact]
    public Task Steam_page_explains_when_steam_is_missing() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();

        var page = app.Services.GetRequiredService<SteamPageViewModel>();
        main.ActivePage = page;
        await AppFixture.WaitUntil(() => page.ShowNotFound);
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("未找到 Steam"));
    });
}
