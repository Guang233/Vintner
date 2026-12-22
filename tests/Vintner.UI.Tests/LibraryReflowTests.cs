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

/// <summary>The covers glide to their new places when another number of them fits in a row (docs/06-ui-design.md §6.1).</summary>
public sealed class LibraryReflowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Covers_glide_along_with_the_sidebar(bool scrolled) => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        app.InitializeAppearance();
        for (var i = 1; i <= 40; i++)
        {
            await app.AddScriptGameAsync($"Game {i:00}");
        }

        var shell = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = shell, Width = 1280, Height = 800 };
        window.Show();
        var page = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => page.IsLoaded && page.Visible.Count == 40);
        AppFixture.Pump();
        await Task.Delay(500, TestContext.Current.CancellationToken); // the first deal is over
        MotionScope.SetForce(window, true);
        var view = window.GetVisualDescendants().OfType<LibraryPageView>().Single();
        var repeater = view.GetVisualDescendants().OfType<ItemsRepeater>().Single(r => r.Name == "GridRepeater");
        var scroller = repeater.FindAncestorOfType<ScrollViewer>()!;
        var sidebar = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "Sidebar");
        if (scrolled)
        {
            scroller.Offset = new Vector(0, 1000);
            AppFixture.Pump();
        }

        foreach (var name in (List<string>)["fold", "unfold"])
        {
            var columns = Columns();
            var before = Places();
            var top = before.Where(p => p.Value.Center.Y > scroller.TranslatePoint(default, window)!.Value.Y).MinBy(p => (Math.Round(p.Value.Y), p.Value.X)).Key;
            shell.ToggleSidebarCommand.Execute(null);
            window.UpdateLayout();
            window.UpdateLayout(); // scrolling is a second pass

            // Laid out for the end at once, but still seen where they were.
            Assert.NotEqual(columns, Columns());
            var stayed = Places().Where(p => before.ContainsKey(p.Key) && Card(p.Key).Opacity == 1).ToList();
            Assert.True(stayed.Count >= 6, $"{stayed.Count} covers glide");
            foreach (var (game, place) in stayed)
            {
                Assert.InRange(Math.Abs(place.X - before[game].X), 0, 2);
                Assert.InRange(Math.Abs(place.Y - before[game].Y), 0, 2);
                Assert.InRange(Math.Abs(place.Width - before[game].Width), 0, 4);
            }

            // No cover lies on another, with those from other rows coming in as well.
            foreach (var row in Places().Values.GroupBy(p => Math.Round(p.Y / 20)))
            {
                var places = row.OrderBy(p => p.X).ToList();
                Assert.All(places.Skip(1).Zip(places), p => Assert.True(p.First.X >= p.Second.Right - 1, $"{name}: {p.Second} and {p.First}"));
            }

            var after = Columns();
            await AppFixture.WaitUntil(() =>
            {
                Assert.Equal(after, Columns()); // no other number of columns on the way
                return sidebar.Bounds.Width is 60 or 220 && repeater.Children.All(c => c.RenderTransform is null && c.Opacity == 1);
            });
            AppFixture.SaveScreenshot(window, $"reflow-{name}-{scrolled}");
            Assert.Equal(scroller.Bounds.Width - 40, repeater.Bounds.Width, 1.0);
            Assert.Equal(before[top].Y, Places()[top].Y, 30.0); // what was being looked at is still there
        }

        window.Close();

        Control Card(object game) => repeater.Children.Single(c => repeater.GetElementIndex(c) >= 0 && c.DataContext == game);
        int Columns() => repeater.Children.Where(c => repeater.GetElementIndex(c) >= 0).GroupBy(c => c.Bounds.Y).Max(g => g.Count());
        Dictionary<object, Rect> Places() => repeater.Children.Where(c => repeater.GetElementIndex(c) >= 0)
            .ToDictionary(c => c.DataContext!, c => new Rect(c.Bounds.Size).TransformToAABB(c.TransformToVisual(window)!.Value));
    });
}
