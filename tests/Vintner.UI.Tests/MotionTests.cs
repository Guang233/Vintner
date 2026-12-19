using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Vintner.Animation;
using Vintner.Controls;
using Vintner.Controls.Charts;

namespace Vintner.UI.Tests;

/// <summary>
/// The designed entrances (docs/06-ui-design.md §6.1) start where they should and come to rest.
/// Every test runs without awaiting, so no other UI test can take a screenshot while entrances
/// are switched on.
/// </summary>
public sealed class MotionTests
{
    [Fact]
    public Task An_entrance_starts_away_comes_to_rest_and_keeps_other_transitions() => Ui.Run(() =>
    {
        var border = new Border
        {
            Width = 40,
            Height = 40,
            Transitions = [new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(100) }],
        };
        var window = Show(border);

        Animated(() =>
        {
            Choreo.Enter(border, Moves.CardDeal);
            Assert.Equal(0, border.Opacity);
            Assert.InRange(border.RenderTransform!.Value.M32, 11, 12); // 12 px below, at 96 %

            Settle(() => border.Opacity == 1 && border.RenderTransform!.Value.IsIdentity);
            Assert.Contains(border.Transitions!, t => t is BrushTransition);
        });
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Switched_content_comes_from_the_side_of_the_switch() => Ui.Run(() =>
    {
        var content = new Border { Width = 40, Height = 40 };
        Reveal.SetKey(content, 1);
        var window = Show(content);

        Animated(() =>
        {
            Reveal.SetKey(content, 2);
            Assert.Equal(Moves.TabForward.X, content.RenderTransform!.Value.M31, 3);

            Reveal.SetKey(content, 0);
            Assert.Equal(-Moves.TabForward.X, content.RenderTransform!.Value.M31, 3);

            Reveal.SetKind(content, RevealKind.Step);
            Reveal.SetKey(content, 1);
            Assert.Equal(Moves.StepForward.X, content.RenderTransform!.Value.M31, 3);
            Settle(() => content.Opacity == 1);
        });
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Shown_elements_play_their_appearance() => Ui.Run(() =>
    {
        var badge = new Border { Width = 40, Height = 20, IsVisible = false };
        Reveal.SetAppear(badge, AppearKind.Badge);
        var window = Show(badge);

        Animated(() =>
        {
            badge.IsVisible = true;
            Assert.Equal(0, badge.Opacity);
            Assert.Equal(Moves.BadgePop.Scale, badge.RenderTransform!.Value.M11, 3);
            Assert.Equal(new RelativePoint(0, 0, RelativeUnit.Relative), badge.RenderTransformOrigin);
            Settle(() => badge.Opacity == 1 && badge.RenderTransform!.Value.IsIdentity);
        });
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Popups_grow_from_what_opened_them()
    {
        Assert.Equal(new RelativePoint(1, 0, RelativeUnit.Relative), PopupMotion.OriginOf(PlacementMode.BottomEdgeAlignedRight));
        Assert.Equal(new RelativePoint(0.5, 1, RelativeUnit.Relative), PopupMotion.OriginOf(PlacementMode.Top));
        Assert.Equal(new RelativePoint(0, 0, RelativeUnit.Relative), PopupMotion.OriginOf(PlacementMode.Pointer));

        return Ui.Run(() =>
        {
            Assert.Same(Moves.Tooltip, PopupMotion.MoveFor(new Popup { Child = new ToolTip() }));
            var menu = PopupMotion.MoveFor(new Popup { Child = new MenuFlyoutPresenter(), Placement = PlacementMode.BottomEdgeAlignedRight })!;
            Assert.Equal(Moves.Menu.Scale, menu.Scale);
            Assert.Equal(new RelativePoint(1, 0, RelativeUnit.Relative), menu.Origin);
            var above = PopupMotion.MoveFor(new Popup { Child = new FlyoutPresenter(), Placement = PlacementMode.Top })!;
            Assert.Equal(-Moves.Flyout.Y, above.Y);
            Assert.Null(PopupMotion.MoveFor(new Popup { Child = new Border() }));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Figures_count_between_values_with_their_own_decimals()
    {
        Assert.Equal("15", StatFigure.Between("10", "20", 0.5));
        Assert.Equal("10", StatFigure.Between(null, "20", 0.5));
        Assert.Equal("1,5", StatFigure.Between(null, "3,0", 0.5));
        Assert.Equal("12:30", StatFigure.Between(null, "12:30", 0.5));
        Assert.Equal("20", StatFigure.Between("10", "20", 1));
    }

    [Fact]
    public Task Figures_count_up_when_their_value_changes() => Ui.Run(() =>
    {
        var figure = new StatFigure { Value = "—" };
        var window = Show(figure);

        Animated(() =>
        {
            figure.Value = "100 h";
            Assert.Equal("0", FirstRun(figure));
            Settle(() => FirstRun(figure) == "100");
        });
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Charts_grow_in_when_their_data_changes() => Ui.Run(() =>
    {
        var chart = new ColumnChart { Width = 200, Height = 120 };
        var window = Show(chart);

        Animated(() =>
        {
            chart.Columns = [new ChartColumn("a", "A", [1]), new ChartColumn("b", "B", [2])];
            Assert.True(chart.Growth < 1);
            Settle(() => chart.Growth == 1);
        });
        window.Close();
        return Task.CompletedTask;
    });

    private static Window Show(Control content)
    {
        var window = new Window { Width = 320, Height = 240, Content = content };
        window.Show();
        AppFixture.Pump();
        return window;
    }

    private static string? FirstRun(StatFigure figure) => (figure.Inlines?.FirstOrDefault() as Avalonia.Controls.Documents.Run)?.Text;

    private static void Animated(Action body)
    {
        Choreo.Instant = false;
        try
        {
            body();
        }
        finally
        {
            Choreo.Instant = true;
        }
    }

    private static void Settle(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "The entrance did not come to rest.");
            Thread.Sleep(16);
            AppFixture.Pump();
        }
    }
}
