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

/// <summary>A clicked cover travels into the hero of its page and back (docs/06-ui-design.md §6.1).</summary>
public sealed class CoverFlightTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_cover_flies_into_its_page_and_back(bool list) => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, page, view, flight) = await ShowAsync(app);
        var clock = new StepClock();
        flight.Clock = clock;
        page.IsListView = list;
        AppFixture.Pump();
        var item = page.Visible.Single(v => v.Title == "Game 3");
        var cover = Cover(view, item);
        var place = Place(cover, flight);

        item.ShowDetailsCommand.Execute(null);
        Assert.True(flight.IsFlying);
        Near(place, flight.Pose.Frame, 1);
        Assert.Equal(0, cover.Opacity); // there is only one of it
        var detail = view.GetVisualDescendants().OfType<GameDetailView>().Single();
        var hero = detail.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Hero");
        Assert.Equal(0, hero.Opacity);
        var host = view.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "DetailHost");
        Assert.Equal(0, host.Opacity); // the page around it fades in later
        await FilmAsync(window, flight, clock, list ? "flight-list-open" : "flight-open");
        Assert.Equal(1, hero.Opacity);
        Assert.False(Root(view).IsVisible);
        Near(Place(hero, flight), flight.Pose.Frame, 12);

        page.Detail!.BackCommand.Execute(null);
        Assert.True(flight.IsFlying);
        Assert.True(Root(view).IsVisible);
        Assert.Equal(0, cover.Opacity);
        await FilmAsync(window, flight, clock, list ? "flight-list-back" : "flight-back");
        Near(place, flight.Pose.Frame, 12);
        Assert.Equal(1, cover.Opacity);
        window.Close();
    });

    [Fact]
    public Task Closing_while_opening_turns_round_and_a_bar_gives_back_its_small_cover() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, page, view, flight) = await ShowAsync(app);
        var item = page.Visible[1];

        item.ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => flight.Pose.Hero > 0.2);
        page.Detail!.BackCommand.Execute(null);
        Assert.InRange(flight.Pose.Hero, 0.2, 1);
        await AppFixture.WaitUntil(() => !flight.IsFlying);
        Assert.Equal(1, Cover(view, item).Opacity);
        Assert.True(Root(view).IsHitTestVisible);
        await AppFixture.WaitUntil(() => Root(view).Opacity == 1);

        item.ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => !flight.IsFlying);
        page.Detail!.SelectedTabIndex = 1;
        var bar = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Hero");
        await AppFixture.WaitUntil(() => Math.Abs(bar.Bounds.Height - GameDetailView.BarHeight) < 0.5);
        page.Detail.BackCommand.Execute(null);
        Assert.Equal(40, flight.Pose.Frame.Width, 1.0);
        Assert.Equal(0, flight.Pose.Hero);
        await AppFixture.WaitUntil(() => !flight.IsFlying);
        window.Close();
    });

    [Fact]
    public Task A_page_opened_for_a_game_the_library_does_not_show_just_appears() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, page, view, flight) = await ShowAsync(app);
        var item = page.Visible[0];
        page.SearchText = "no such game";
        await AppFixture.WaitUntil(() => page.Visible.Count == 0);

        item.ShowDetailsCommand.Execute(null);
        Assert.False(flight.IsFlying);
        Assert.False(Root(view).IsVisible);
        page.Detail!.BackCommand.Execute(null);
        Assert.False(flight.IsFlying);
        Assert.True(Root(view).IsVisible);
        window.Close();
    });

    private static async Task<(MainWindow Window, LibraryPageViewModel Page, LibraryPageView View, CoverFlight Flight)> ShowAsync(AppFixture app)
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
        return (window, page, view, view.GetVisualDescendants().OfType<CoverFlight>().Single());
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
            Assert.True(shot < 40, "The flight does not end.");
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
