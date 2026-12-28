using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Animation;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.Views;
using Vintner.Views.Library;

namespace Vintner.UI.Tests;

/// <summary>A scrolled game page stays where the user put it.</summary>
public sealed class DetailScrollTests
{
    [Fact]
    public Task Opening_a_select_far_down_does_not_scroll_the_page() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, detail, view) = await ShowAsync(app);
        var page = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Page");
        var opened = 0;
        for (var tab = 1; tab <= GameDetailViewModel.LogsTabIndex; tab++)
        {
            detail.SelectedTabIndex = tab;
            AppFixture.Pump();
            foreach (var box in view.GetVisualDescendants().OfType<ComboBox>().Where(b => b.IsEffectivelyVisible && b.ItemCount > 0).ToList())
            {
                page.Offset = new Vector(0, page.Offset.Y + box.TranslatePoint(default, page)!.Value.Y - 250);
                AppFixture.Pump();
                var before = page.Offset.Y;
                box.Focus();
                box.IsDropDownOpen = true;
                AppFixture.Pump();
                Assert.Equal(before, page.Offset.Y, 0.5);
                box.IsDropDownOpen = false;
                AppFixture.Pump();
                Assert.Equal(before, page.Offset.Y, 0.5);
                opened += before > 200 ? 1 : 0;
            }
        }

        Assert.True(opened > 0 || !OperatingSystem.IsLinux(), // the long tab is about Proton
             "Nothing was far down.");
        window.Close();
    });

    [Fact]
    public Task A_bar_stays_a_bar_when_another_tab_is_chosen() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var (window, detail, view) = await ShowAsync(app);
        MotionScope.SetForce(window, true);
        var page = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Page");
        var hero = view.GetVisualDescendants().OfType<Border>().Single(s => s.Name == "Hero");
        var full = hero.Bounds.Height;
        for (var tab = 1; tab <= GameDetailViewModel.LogsTabIndex; tab++)
        {
            // Far beyond the bar on every tab; just at the bar and before it on one.
            foreach (var scrolled in tab == 1 ? new[] { 1000.0, full - GameDetailView.BarHeight + 5, 120 } : [1000.0])
            {
                detail.SelectedTabIndex = 0;
                await AppFixture.WaitUntil(() => Math.Abs(hero.Bounds.Height - full) < 0.01);
                page.Offset = new Vector(0, scrolled);
                AppFixture.Pump();
                var height = hero.Bounds.Height;
                detail.SelectedTabIndex = tab;
                for (var i = 0; i < 40; i++)
                {
                    window.UpdateLayout();
                    Assert.True(hero.Bounds.Height <= height + 0.5, $"tab {tab} from {scrolled}: {height} became {hero.Bounds.Height}");
                    height = hero.Bounds.Height;
                    await Task.Delay(16);
                    AppFixture.Pump();
                }

                Assert.Equal(GameDetailView.BarHeight, height, 0.5);
            }
        }

        window.Close();
    });

    private static async Task<(MainWindow Window, GameDetailViewModel Detail, GameDetailView View)> ShowAsync(AppFixture app)
    {
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        app.AddFakeRunners();
        await app.AddScriptGameAsync("Game", translated: true);
        var window = new MainWindow { DataContext = app.Services.GetRequiredService<MainWindowViewModel>(), Width = 1280, Height = 640 };
        window.Show();
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.IsLoaded && library.Visible.Count == 1);
        library.Visible[0].ShowDetailsCommand.Execute(null);
        AppFixture.Pump();
        return (window, library.Detail!, window.GetVisualDescendants().OfType<GameDetailView>().Single());
    }
}
