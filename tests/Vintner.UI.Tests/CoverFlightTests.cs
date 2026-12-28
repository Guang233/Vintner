using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Animation;
using Vintner.Controls;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.Views;
using Vintner.Views.Library;

namespace Vintner.UI.Tests;

/// <summary>A clicked cover travels into the hero of its page and back.</summary>
public sealed class CoverFlightTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_cover_flies_into_its_page_and_back(bool list) => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, page, view) = await ShowAsync(app);
        page.IsListView = list;
        AppFixture.Pump();
        await AppFixture.WaitUntil(() => view.Spare is not null); // prepared before it is needed
        var prepared = view.Spare!;
        var item = page.Visible.Single(v => v.Title == "Game 3");
        var cover = Cover(view, item);
        var place = Place(cover, view);
        var clock = new StepClock();

        prepared.CoverFlight.Clock = clock;
        item.ShowDetailsCommand.Execute(null);
        Assert.Same(prepared, Host(view).Content);
        var detail = prepared;
        var flight = detail.CoverFlight;
        Assert.True(flight.IsFlying);
        Near(place, flight.Pose.Frame, 1);
        Assert.Equal(0, cover.Opacity); // there is only one of it
        Assert.Equal(0, Part(detail, "HeroPicture").Opacity);
        Assert.Equal(0, Part(detail, "BackRow").Opacity);
        await FilmAsync(window, flight, clock, list ? "flight-list-open" : "flight-open");
        Assert.Equal(1, Part(detail, "HeroPicture").Opacity);
        Assert.Equal(1, Part(detail, "BackRow").Opacity);
        Assert.Null(Part(detail, "HeroBar").RenderTransform);
        Assert.False(Root(view).IsVisible);
        Near(Place(Part(detail, "Hero"), view), flight.Pose.Frame, 1);

        page.Detail!.BackCommand.Execute(null);
        Assert.True(flight.IsFlying);
        Assert.Equal(0, cover.Opacity);
        await FilmAsync(window, flight, clock, list ? "flight-list-back" : "flight-back");
        Near(place, flight.Pose.Frame, 1);
        Assert.Equal(1, cover.Opacity);
        AssertLibraryAtRest(view);
        Assert.False(Host(view).IsVisible);
        window.Close();
    });

    [Fact]
    public Task Closing_while_opening_turns_round_and_a_bar_closes_as_a_whole_page() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, page, view) = await ShowAsync(app);
        var item = page.Visible[1];

        item.ShowDetailsCommand.Execute(null);
        var flight = ((GameDetailView)Host(view).Content!).CoverFlight;
        await AppFixture.WaitUntil(() => flight.Pose.Hero > 0.2);
        var turned = flight.Pose.Frame;
        page.Detail!.BackCommand.Execute(null);
        Near(turned, flight.Pose.Frame, 1);
        await AppFixture.WaitUntil(() => !flight.IsFlying);
        Assert.Equal(1, Cover(view, item).Opacity);
        AssertLibraryAtRest(view);

        item.ShowDetailsCommand.Execute(null);
        var detail = (GameDetailView)Host(view).Content!;
        Assert.NotSame(flight, detail.CoverFlight); // a page is not used for a second game
        flight = detail.CoverFlight;
        await AppFixture.WaitUntil(() => !flight.IsFlying);
        page.Detail!.SelectedTabIndex = 1;
        await AppFixture.WaitUntil(() => Math.Abs(Part(detail, "Hero").Bounds.Height - GameDetailView.BarHeight) < 0.5);
        page.Detail.BackCommand.Execute(null);
        Assert.False(flight.IsFlying);
        flight = view.PageFlight;
        Assert.True(flight.IsFlying);
        Near(new Rect(view.Bounds.Size), flight.Pose.Frame, 1);
        Assert.Equal(0, flight.Pose.Hero);
        Assert.Equal(1, detail.Opacity);

        // Another game opened before that one is home.
        page.Visible[2].ShowDetailsCommand.Execute(null);
        Assert.False(flight.IsFlying);
        Assert.Equal(1, Cover(view, item).Opacity);
        flight = ((GameDetailView)Host(view).Content!).CoverFlight;
        Assert.True(flight.IsFlying);
        await AppFixture.WaitUntil(() => !flight.IsFlying);
        Assert.True(page.HasDetail && Host(view).IsVisible && !Root(view).IsVisible);
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_scrolled_page_shrinks_into_its_cover(bool list) => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, page, view) = await ShowAsync(app);
        page.IsListView = list;
        AppFixture.Pump();
        var item = page.Visible.Single(v => v.Title == "Game 3");
        item.ShowDetailsCommand.Execute(null);
        var detail = (GameDetailView)Host(view).Content!;
        await AppFixture.WaitUntil(() => !detail.CoverFlight.IsFlying);
        page.Detail!.SelectedTabIndex = 1;
        await AppFixture.WaitUntil(() => Math.Abs(Part(detail, "Hero").Bounds.Height - GameDetailView.BarHeight) < 0.5);

        var clock = new StepClock();
        view.PageFlight.Clock = clock;
        page.Detail.BackCommand.Execute(null);
        Assert.Equal(0, Cover(view, item).Opacity);
        await FilmAsync(window, view.PageFlight, clock, list ? "flight-list-page-back" : "flight-page-back");
        Near(Place(Cover(view, item), view), view.PageFlight.Pose.Frame, 1);
        Assert.Equal(1, Cover(view, item).Opacity);
        AssertLibraryAtRest(view);
        Assert.False(Host(view).IsVisible);
        window.Close();
    });

    [Fact]
    public Task A_page_opened_for_a_game_the_library_does_not_show_just_appears() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, page, view) = await ShowAsync(app);
        var item = page.Visible[0];
        page.SearchText = "no such game";
        await AppFixture.WaitUntil(() => page.Visible.Count == 0);

        item.ShowDetailsCommand.Execute(null);
        var flight = ((GameDetailView)Host(view).Content!).CoverFlight;
        Assert.False(flight.IsFlying);
        Assert.False(Root(view).IsVisible);
        page.Detail!.BackCommand.Execute(null);
        Assert.False(flight.IsFlying);
        Assert.True(Root(view).IsVisible);
        Assert.False(Host(view).IsVisible);
        window.Close();
    });

    [Fact]
    public void A_glide_starts_gently_and_never_turns_back()
    {
        var steps = Enumerable.Range(0, 101).Select(i => Moves.CoverOpen.Ease(i / 100.0)).ToList();
        var speeds = steps.Zip(steps.Skip(1), (a, b) => b - a).ToList();
        Assert.All(speeds, s => Assert.True(s >= 0));
        Assert.True(speeds[0] < speeds.Max() / 20);
        Assert.Equal(0.999, steps[99], 0.001);
    }

    private static ContentControl Host(LibraryPageView view) => view.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "DetailHost");

    private static Control Part(GameDetailView detail, string name) => detail.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);

    private static void AssertLibraryAtRest(LibraryPageView view)
    {
        var root = Root(view);
        Assert.True(root.IsVisible && root.IsHitTestVisible);
        Assert.Equal(1, root.Opacity);
        Assert.Null(root.CacheMode); // a cached library would be redrawn whole for every hover
        var stage = (Panel)root.Parent!;
        Assert.Equal(1, stage.Opacity);
        Assert.Null(stage.RenderTransform);
    }

    private static async Task<(MainWindow Window, LibraryPageViewModel Page, LibraryPageView View)> ShowAsync(AppFixture app)
    {
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        for (var i = 1; i <= 8; i++)
        {
            var game = await app.AddScriptGameAsync("Game " + i);
            if (i == 3)
            {
                game.Cover = new MediaRef { LocalPath = app.MakeImage("cover", 300, 450, Avalonia.Media.Colors.OrangeRed, Avalonia.Media.Colors.Purple) };
                game.Hero = new MediaRef { LocalPath = app.MakeImage("hero", 1920, 620, Avalonia.Media.Colors.DarkSlateBlue, Avalonia.Media.Colors.Teal) };
                await app.Services.GetRequiredService<LibraryService>().UpdateAsync(game);
            }
        }

        var window = new MainWindow { DataContext = app.Services.GetRequiredService<MainWindowViewModel>(), Width = 1280, Height = 720 };
        window.Show();
        var page = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => page.IsLoaded && page.Visible.Count == 8);
        await AppFixture.WaitUntil(() => page.Visible.Single(v => v.Title == "Game 3").HasCoverImage);
        AppFixture.Pump();
        MotionScope.SetForce(window, true);
        var view = window.GetVisualDescendants().OfType<LibraryPageView>().Single();
        return (window, page, view);
    }

    private static Grid Root(LibraryPageView view) => view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "LibraryRoot");

    private static Border Cover(LibraryPageView view, GameItemViewModel item) =>
        view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("Cover") && b.DataContext == item && b.IsEffectivelyVisible);

    private static Rect Place(Visual part, Visual on) => new Rect(part.Bounds.Size).TransformToAABB(part.TransformToVisual(on)!.Value);

    private static void Near(Rect expected, Rect actual, double tolerance)
    {
        Assert.Equal(expected.X, actual.X, tolerance);
        Assert.Equal(expected.Y, actual.Y, tolerance);
        Assert.Equal(expected.Width, actual.Width, tolerance);
        Assert.Equal(expected.Height, actual.Height, tolerance);
    }

    /// <summary>Steps through the flight to its end, with a picture of every step.</summary>
    private static async Task FilmAsync(Window window, CoverFlight flight, StepClock clock, string name)
    {
        for (var shot = 0; flight.IsFlying; shot++)
        {
            Assert.True(shot < 60, "The flight does not end.");
            AppFixture.SaveScreenshot(window, $"{name}-{shot:00}");
            clock.Now += TimeSpan.FromMilliseconds(50);
            await Task.Delay(20);
            AppFixture.Pump();
        }

        AppFixture.SaveScreenshot(window, $"{name}-99");
    }

    private sealed class StepClock : TimeProvider
    {
        public TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }
}
