using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Controls;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.ViewModels.Runtime;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>
/// Every page with real data at the window proportions people use: ultrawide, 16:9, 16:10,
/// 4:3, square and a tall (portrait) window, each also at the minimum size.
/// </summary>
public sealed class LayoutSweepTests
{
    public static readonly (string Name, int Width, int Height)[] Shapes =
    [
        ("min", 960, 600),
        ("21x9", 2240, 960),
        ("16x9", 1600, 900),
        ("16x10", 1440, 900),
        ("4x3", 1200, 900),
        ("square", 1000, 1000),
        ("tall", 960, 1500),
    ];

    [Fact]
    public Task Pages_fit_every_window_shape() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        using var app = new AppFixture();
        app.AddFakeRunners();
        SteamUiTests.CreateSteam(app);
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        var games = await StatsUiTests.SeedAsync(app);
        Avalonia.Media.Color C(string hex) => Avalonia.Media.Color.Parse(hex);
        var library = app.Services.GetRequiredService<LibraryService>();
        string[][] palette = [["#3a1c71", "#d76d77"], ["#0f2027", "#2c5364"], ["#ff512f", "#dd2476"], ["#11998e", "#38ef7d"], ["#8e2de2", "#4a00e0"], ["#f12711", "#f5af19"]];
        for (var i = 0; i < games.Count; i++)
        {
            games[i].Cover = new MediaRef { LocalPath = app.MakeImage("cover" + i, 300, 450, C(palette[i][0]), C(palette[i][1])) };
            games[i].Developers = ["Studio Example"];
            games[i].ReleaseDate = "2015-10-23";
            await library.UpdateAsync(games[i]);
        }

        games[0].Hero = new MediaRef { LocalPath = app.MakeImage("hero", 1920, 620, C("#0f2027"), C("#2c5364")) };
        await library.UpdateAsync(games[0]);
        for (var i = 0; i < 8; i++)
        {
            await app.AddScriptGameAsync("Game " + (i + 1));
        }

        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var libraryPage = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => libraryPage.IsLoaded && libraryPage.Visible.Count == 14);
        var steam = app.Services.GetRequiredService<SteamPageViewModel>();
        var stats = app.Services.GetRequiredService<StatsPageViewModel>();
        var runtime = app.Services.GetRequiredService<RuntimePageViewModel>();
        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();

        foreach (var (name, width, height) in Shapes)
        {
            window.Width = width;
            window.Height = height;
            AppFixture.Pump();

            main.ActivePage = libraryPage;
            libraryPage.IsListView = false;
            await Shot(window, $"layout-{name}-library");
            AssertOneHeaderLine(window, "library");
            AssertCoversFillTheRow(window, name);
            if (name == "16x9")
            {
                // Hovering a cover in the first row lifts it without anything cutting it off.
                var card = Shown(window).OfType<Vintner.Views.Library.CoverCardView>().First();
                window.MouseMove(card.TranslatePoint(new Point(card.Bounds.Width / 2, 60), window)!.Value, Avalonia.Input.RawInputModifiers.None);
                AppFixture.Pump();
                await Task.Delay(700, TestContext.Current.CancellationToken);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                AppFixture.Pump();
                AppFixture.SaveScreenshot(window, "layout-16x9-hover");
                var lift = card.GetVisualDescendants().OfType<Border>().First(b => b.Name == "Lift");
                Assert.False(lift.RenderTransform!.Value.IsIdentity); // it did lift
                var viewport = lift.GetVisualAncestors().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First();
                var corners = new[] { new Point(0, 0), new Point(lift.Bounds.Width, lift.Bounds.Height) }.Select(c => lift.TranslatePoint(c, viewport)!.Value).ToList();
                Assert.True(new Rect(viewport.Bounds.Size).Contains(new Rect(corners[0], corners[1])), $"the lifted cover {new Rect(corners[0], corners[1])} leaves the viewport {viewport.Bounds.Size}");
                Assert.DoesNotContain(lift.GetVisualAncestors().TakeWhile(v => v != viewport), v => v.ClipToBounds);
                window.MouseMove(new Point(5, 5), Avalonia.Input.RawInputModifiers.None);
                AppFixture.Pump();
            }

            if (name == "min")
            {
                // A plain mouse wheel moves the chip row that only scrolls sideways.
                var chips = Shown(window).OfType<ScrollViewer>().Single(v => v.Classes.Contains("Chips"));
                Assert.True(chips.Extent.Width > chips.Viewport.Width, "the chip row should overflow at the minimum size");
                var room = chips.Extent.Width - chips.Viewport.Width;
                window.MouseWheel(chips.TranslatePoint(new Point(chips.Bounds.Width / 2, chips.Bounds.Height / 2), window)!.Value, new Vector(0, -1));
                AppFixture.Pump();
                Assert.InRange(chips.Offset.X, Math.Min(Vintner.Controls.SidewaysWheel.Step, room) - 2, Vintner.Controls.SidewaysWheel.Step); // to the end, within layout rounding
                chips.Offset = default;
            }

            libraryPage.IsListView = true;
            await Shot(window, $"layout-{name}-list");
            var developer = Shown(window).OfType<TextBlock>().Any(t => t.Classes.Contains("Developer"));
            Assert.Equal(width >= 1440, developer); // the developer column needs a wide list
            libraryPage.IsListView = false;

            libraryPage.Visible.Single(v => v.Title == games[0].Title).ShowDetailsCommand.Execute(null);
            await AppFixture.WaitUntil(() => libraryPage.Detail?.HasHeroImage == true);
            await Shot(window, $"layout-{name}-detail");
            AssertOneHeaderLine(window, "detail");
            var hero = Shown(window).OfType<Border>().Single(b => b.Name == "Hero");
            Assert.InRange(hero.Bounds.Height, 220, Math.Max(220, height * 0.45) + 1);
            AssertColumnsStackWhenNarrow(window, name);
            libraryPage.Detail!.BackCommand.Execute(null);

            main.ActivePage = stats;
            await AppFixture.WaitUntil(() => stats.IsLoaded);
            stats.Range = 3;
            await AppFixture.WaitUntil(() => stats.Report?.Period.Days > 300);
            await Shot(window, $"layout-{name}-stats");
            if (name == "min")
            {
                // Scrolled, the top edge under the header fades too.
                var scroller = Shown(window).OfType<ScrollViewer>().First(v => v.TemplatedParent is null && v.Extent.Height > v.Viewport.Height);
                scroller.Offset = new Vector(0, 120);
                AppFixture.Pump();
                var mask = (Avalonia.Media.LinearGradientBrush)scroller.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First().OpacityMask!;
                Assert.Equal(Avalonia.Media.Colors.Transparent, mask.GradientStops[0].Color);
                await Shot(window, "layout-min-stats-scrolled");
                scroller.Offset = default;
            }

            AssertOneHeaderLine(window, "stats");
            AssertColumnsStackWhenNarrow(window, name);
            foreach (var figure in Shown(window).OfType<StatFigure>())
            {
                // No headline figure is cut off: its text fits the tile it is on.
                figure.Measure(Avalonia.Size.Infinity);
                Assert.True(figure.DesiredSize.Width <= figure.Bounds.Width + 0.5, $"{name}: \"{figure.Value}\" is cut off");
            }


            main.ActivePage = steam;
            await AppFixture.WaitUntil(() => steam.Apps.Count == 2);
            await Shot(window, $"layout-{name}-steam");
            AssertOneHeaderLine(window, "steam");

            main.ActivePage = runtime;
            await AppFixture.WaitUntil(() => runtime.Installed.Count > 0);
            await Shot(window, $"layout-{name}-runtime");
            AssertOneHeaderLine(window, "runtime");

            main.ActivePage = settings;
            await Shot(window, $"layout-{name}-settings");
            AssertOneHeaderLine(window, "settings");
            if (name == "min")
            {
                // The categories do not all fit in a low window: the list scrolls to the last one.
                var categoryList = Shown(window).OfType<ListBox>().Single(l => l.Name == "CategoryList");
                var first = settings.SelectedCategory;
                settings.SelectedCategory = settings.Categories[^1];
                AppFixture.Pump();
                var last = categoryList.ContainerFromIndex(settings.Categories.Count - 1)!;
                var bottom = last.TranslatePoint(new Point(0, last.Bounds.Height), categoryList)!.Value.Y;
                Assert.InRange(bottom, 0, categoryList.Bounds.Height + 0.5);
                Assert.True(categoryList.TranslatePoint(new Point(0, categoryList.Bounds.Height), window)!.Value.Y <= height);
                await Shot(window, "layout-min-settings-last");
                settings.SelectedCategory = first;
            }

            var categories = Shown(window).OfType<ListBox>().Single(l => l.Name == "CategoryList");
            var group = Shown(window).OfType<Island>().First(i => i.Classes.Contains("Group"));
            var gap = group.TranslatePoint(default, window)!.Value.X - categories.TranslatePoint(new Avalonia.Point(categories.Bounds.Width, 0), window)!.Value.X;
            Assert.InRange(gap, 0, 40); // next to the categories, not floating in the middle
            Assert.InRange(group.Bounds.Width, 300, 802);

            // In a wide window the settings column sits in the middle, the space shared on both sides.
            var page = Shown(window).OfType<Vintner.Views.Pages.SettingsPageView>().Single();
            var left = categories.TranslatePoint(default, page)!.Value.X;
            var right = page.Bounds.Width - group.TranslatePoint(new Point(group.Bounds.Width, 0), page)!.Value.X;
            Assert.True(Math.Abs(left - right) < 60 || right < 60, $"{name}: settings column off centre ({left:0} px left, {right:0} px right)");
        }
    });

    [Fact]
    public void Covers_keep_about_their_size_and_fill_the_row()
    {
        foreach (var available in new[] { 400.0, 700, 830, 1100, 1400, 2000 })
        {
            var width = Vintner.Views.Library.LibraryPageView.CoverWidthFor(available);
            var columns = Math.Round((available + 28) / (width + 28));
            Assert.InRange(width, 150, 260);
            Assert.InRange(available - ((columns * width) + ((columns - 1) * 28)), 0, columns); // only rounding is left over
        }

        Assert.Equal(180, Vintner.Views.Library.LibraryPageView.CoverWidthFor((4 * 180) + (3 * 28)));
    }

    [Fact]
    public void Tiles_fold_into_full_rows()
    {
        Assert.Equal(4, AdaptiveGrid.ColumnsFor(4, 1000, 220, 16, 4));
        Assert.Equal(2, AdaptiveGrid.ColumnsFor(4, 900, 220, 16, 4)); // never 3 and a lone one
        Assert.Equal(1, AdaptiveGrid.ColumnsFor(4, 400, 220, 16, 4));
        Assert.Equal(3, AdaptiveGrid.ColumnsFor(3, 800, 220, 16, 4));
    }

    [Fact]
    public void The_hero_follows_the_window_shape()
    {
        Assert.Equal(1240 / 3.1, Vintner.Views.Library.GameDetailView.HeroHeight(1240, 1000), 3); // the artwork's own shape
        Assert.Equal(900 * 0.45, Vintner.Views.Library.GameDetailView.HeroHeight(2000, 900), 3); // a wide window keeps room below
        Assert.Equal(220, Vintner.Views.Library.GameDetailView.HeroHeight(600, 600)); // never flatter than its title and buttons
    }

    [Fact]
    public void Heat_cells_widen_only_past_their_largest_square()
    {
        Assert.Equal(new Avalonia.Size(18, 18), Vintner.Controls.Charts.HeatGrid.CellSize(20 * 24, 24, 36, 1.6));
        Assert.Equal(new Avalonia.Size(48, 36), Vintner.Controls.Charts.HeatGrid.CellSize(50 * 24, 24, 36, 1.6));
        Assert.Equal(new Avalonia.Size(36, 36), Vintner.Controls.Charts.HeatGrid.CellSize(50 * 24, 24, 36, 1));
    }

    [Fact]
    public Task Breakpoints_follow_the_control_width() => Ui.Run(async () =>
    {
        Assert.Equal([("Wide", 1000.0), ("Wider", 1300.0)], Responsive.Parse("Wide:1000  Wider:1300"));
        var border = new Border();
        Responsive.SetClasses(border, "Wide:300");
        var window = new Window { Width = 400, Height = 100, Content = border };
        window.Show();
        AppFixture.Pump();
        Assert.Contains("Wide", border.Classes);
        window.Width = 200;
        AppFixture.Pump();
        await Task.Yield();
        Assert.DoesNotContain("Wide", border.Classes);
        window.Close();
    });

    [Fact]
    public void Sideways_scrollers_fade_left_and_right()
    {
        var mask = (Avalonia.Media.LinearGradientBrush)ScrollFade.MaskFor(0, 100, 300, horizontal: true)!;
        Assert.Equal(new Avalonia.RelativePoint(1, 0, Avalonia.RelativeUnit.Relative), mask.EndPoint);
        Assert.Equal(Avalonia.Media.Colors.Transparent, mask.GradientStops[^1].Color);
    }

    private static IEnumerable<Avalonia.Visual> Shown(Window window) =>
        window.GetVisualDescendants().Where(v => v.IsEffectivelyVisible);

    /// <summary>The cover columns end within a few pixels of the row's end, at every width.</summary>
    private static void AssertCoversFillTheRow(Window window, string name)
    {
        var repeater = Shown(window).OfType<ItemsRepeater>().Single(r => r.Name == "GridRepeater");
        var right = repeater.GetVisualChildren().OfType<Control>().Where(c => c.IsVisible).Max(c => c.Bounds.Right);
        Assert.True(repeater.Bounds.Width - right < 8, $"{name}: {repeater.Bounds.Width - right:0} px left over to the right of the covers");
    }

    /// <summary>The page title, its toolbar and the window controls share one centre line.</summary>
    private static void AssertOneHeaderLine(Window window, string page)
    {
        double Middle(Visual v) => v.TranslatePoint(new Point(0, v.Bounds.Height / 2), window)!.Value.Y;
        Rect InWindow(Visual v) => new(v.TranslatePoint(default, window)!.Value, v.Bounds.Size);
        var close = Shown(window).OfType<Button>().Single(b => b.Name == "CloseButton");
        var controls = InWindow((Visual)close.GetVisualParent()!);
        var line = Middle(close);
        var title = Shown(window).OfType<TextBlock>().Single(t => t.Classes.Contains("Title1") || (t.GetVisualParent() is StackPanel p && p.Children.OfType<Button>().Any(b => b.Classes.Contains("Back"))));
        Assert.True(Math.Abs(Middle(title) - line) < 1.5, $"{page}: the title is centred at {Middle(title):0.0}, the window controls at {line:0.0}");

        if (title.FindAncestorOfType<PageHeader>() is { } header && header.Children.Count > 1 && header.Children[1].IsVisible)
        {
            var tools = header.Children[1];
            Assert.False(InWindow(tools).Intersects(InWindow(title)), $"{page}: the toolbar covers the title");
            Assert.False(InWindow(tools).Intersects(controls), $"{page}: the toolbar runs under the window controls");
            if (!header.IsWrapped)
            {
                Assert.True(Math.Abs(Middle(tools) - line) < 1.5, $"{page}: the toolbar is centred at {Middle(tools):0.0}, the window controls at {line:0.0}");
            }
        }
    }

    /// <summary>Content columns sit side by side when there is room and stack when there is not.</summary>
    private static void AssertColumnsStackWhenNarrow(Window window, string name)
    {
        var panels = Shown(window).OfType<SplitPanel>().ToList();
        Assert.NotEmpty(panels);
        foreach (var panel in panels)
        {
            Assert.Equal(panel.Bounds.Width < panel.StackBelow, panel.IsStacked);
            if (name is "min" or "square" or "tall")
            {
                Assert.True(panel.IsStacked, $"{name}: {panel.Bounds.Width:0} px wide and still two columns");
            }
        }
    }

    private static async Task Shot(Window window, string name)
    {
        AppFixture.Pump();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, name);

        // A page's scroll area that has more to show fades at that edge rather than cutting
        // its content off in a hard line under the header.
        foreach (var viewer in Shown(window).OfType<ScrollViewer>().Where(v => v.TemplatedParent is null
                     && v.VerticalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
                     && v.Extent.Height > v.Viewport.Height + 1))
        {
            Assert.True(ScrollFade.GetIsEnabled(viewer), $"{name}: a scroll area ({viewer.Bounds.Size}) cuts its content off at the edge");
        }
    }
}
