using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Vintner.Animation;
using Vintner.Controls;
using Vintner.Controls.Charts;
using Vintner.ViewModels;

namespace Vintner.UI.Tests;

/// <summary>
/// The designed entrances (docs/06-ui-design.md §6.1) start where they should, come to rest and
/// hand the element back to its styles. Entrances stay instant for every other test (so their
/// screenshots show finished layouts); these switch them on for their own window only.
/// </summary>
public sealed class MotionTests
{
    [Fact]
    public Task An_entrance_starts_away_comes_to_rest_and_keeps_other_transitions() => Ui.Run(async () =>
    {
        var border = new Border
        {
            Width = 40,
            Height = 40,
            Transitions = [new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(100) }],
        };
        var window = Show(border);

        Choreo.Enter(border, Moves.CardDeal);
        Assert.Equal(0, border.Opacity);
        Assert.InRange(border.RenderTransform!.Value.M32, 11, 12); // 12 px below, at 96 %

        await Settle(() => border.Opacity == 1 && IsAtRest(border));
        Assert.Contains(border.Transitions!, t => t is BrushTransition);

        // Once over, the element's own transitions are back as they were.
        await Settle(() => border.RenderTransform is null);
        Assert.Single(border.Transitions!);
        window.Close();
    });

    [Fact]
    public Task A_finished_entrance_hands_opacity_back_to_the_styles() => Ui.Run(async () =>
    {
        var border = new Border { Width = 40, Height = 40, Classes = { "Dim" } };
        var window = Show(border);
        window.Styles.Add(new Style(x => x.OfType<Border>().Class("Dim"))
        {
            Setters = { new Setter(Visual.OpacityProperty, 0.4) },
        });
        AppFixture.Pump();
        Assert.Equal(0.4, border.Opacity);

        Choreo.Enter(border, Moves.RowDeal);
        await Settle(() => border.Opacity == 0.4);
        window.Close();
    });

    [Fact]
    public Task Switched_content_comes_from_the_side_of_the_switch() => Ui.Run(async () =>
    {
        var content = new Border { Width = 40, Height = 40 };
        Reveal.SetKey(content, 1);
        var window = Show(content);

        Reveal.SetKey(content, 2);
        Assert.Equal(Moves.TabForward.X, content.RenderTransform!.Value.M31, 3);

        Reveal.SetKey(content, 0);
        Assert.Equal(-Moves.TabForward.X, content.RenderTransform!.Value.M31, 3);

        Reveal.SetKind(content, RevealKind.Step);
        Reveal.SetKey(content, 1);
        Assert.Equal(Moves.StepForward.X, content.RenderTransform!.Value.M31, 3);
        await Settle(() => content.Opacity == 1);
        window.Close();
    });

    [Fact]
    public Task Entries_after_a_removed_one_glide_up() => Ui.Run(async () =>
    {
        var items = new System.Collections.ObjectModel.ObservableCollection<string>(["a", "b", "c", "d"]);
        var list = new ItemsControl
        {
            ItemsSource = items,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((_, _) => new Border { Height = 30 }),
        };
        CloseUp.SetIsEnabled(list, true);
        var window = Show(list);

        items.Load(["a", "d"], s => s);
        window.UpdateLayout();

        Assert.Equal(["a", "d"], items);
        Assert.Null(list.ContainerFromIndex(0)!.RenderTransform); // above the gap: untouched
        var last = list.ContainerFromIndex(1)!;
        Assert.Equal(30, last.Bounds.Y);
        Assert.Equal(60, last.RenderTransform!.Value.M32, 1.0); // still seen where it was
        Assert.Equal(1, last.Opacity);
        await Settle(() => last.RenderTransform is null);
        window.Close();
    });

    [Fact]
    public void A_list_is_rebuilt_unless_entries_were_only_removed()
    {
        var items = new System.Collections.ObjectModel.ObservableCollection<string>(["a", "b", "c"]);
        var actions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        items.CollectionChanged += (_, e) => actions.Add(e.Action);

        items.Load(["a", "b", "c"], s => s);
        Assert.Empty(actions);
        items.Load(["b", "c"], s => s);
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Remove], actions);
        items.Load(["c", "b"], s => s);
        Assert.Equal(["c", "b"], items);
        items.Load([], s => s);
        Assert.Empty(items);
    }

    [Fact]
    public void Fills_mix_by_how_opaque_they_are()
    {
        // Hover wash (black at 4 %) to the selected tint: never darker than the tint itself.
        var tint = Avalonia.Media.Color.Parse("#F6DFE6");
        var half = FillTransition.Mix(0.5, Avalonia.Media.Color.Parse("#0A000000"), tint);
        Assert.InRange(half.R, 230, tint.R);
        Assert.InRange(half.A, 130, 134);
        Assert.Equal(tint, FillTransition.Mix(1, Avalonia.Media.Colors.Transparent, tint));
        Assert.Equal(tint.R, FillTransition.Mix(0.3, Avalonia.Media.Colors.Transparent, tint).R);
    }

    [Fact]
    public Task Shown_elements_play_their_appearance() => Ui.Run(async () =>
    {
        var badge = new Border { Width = 40, Height = 20, IsVisible = false };
        Reveal.SetAppear(badge, AppearKind.Badge);
        var window = Show(badge);

        badge.IsVisible = true;
        Assert.Equal(0, badge.Opacity);
        Assert.Equal(Moves.BadgePop.Scale, badge.RenderTransform!.Value.M11, 3);
        Assert.Equal(new RelativePoint(0, 0, RelativeUnit.Relative), badge.RenderTransformOrigin);
        await Settle(() => badge.Opacity == 1 && IsAtRest(badge));
        window.Close();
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

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 1.25)]
    [InlineData(false, 1.25)]
    public Task A_closed_popup_leaves_a_picture_that_fades(bool menu, double scaling) => Ui.Run(async () =>
    {
        var button = new Button
        {
            Content = "Open",
            Flyout = new MenuFlyout { Items = { new MenuItem { Header = "First" }, new MenuItem { Header = "Second" } } },
        };
        var select = new ComboBox { ItemsSource = new List<string> { "One", "Two", "Three" }, SelectedIndex = 1 };
        AutomationProperties.SetName(select, "Number");
        var window = Show(new StackPanel { Margin = new Thickness(40), Spacing = 12, Children = { menu ? button : select } });
        window.SetRenderScaling(scaling);
        for (var round = 0; round < 2; round++)
        {
            if (menu)
            {
                button.Flyout.ShowAt(button);
            }
            else
            {
                select.IsDropDownOpen = true;
            }

            AppFixture.Pump();
            var content = window.GetVisualDescendants().OfType<OverlayPopupHost>().Single().Presenter!.Child!;
            await Settle(() => content.Opacity == 1 && content.RenderTransform is null);
            var place = content.TranslatePoint(default, window);
            var size = content.Bounds.Size;
            var open = AppFixture.SaveScreenshot(window, $"popup-open-{menu}-{scaling}");

            button.Flyout.Hide();
            select.IsDropDownOpen = false;

            Assert.Empty(window.GetVisualDescendants().OfType<OverlayPopupHost>()); // closed at once
            var picture = Pictures(window).Single();
            window.UpdateLayout();
            Assert.Equal(place, picture.TranslatePoint(default, window));
            Assert.Equal(size, picture.Bounds.Size);
            Assert.False(picture.IsHitTestVisible);
            if (round == 0)
            {
                AppFixture.Pump(); // the fade has begun; hold it at its first frame
                var transitions = picture.Transitions;
                picture.Transitions = null;
                picture.Opacity = 1;
                var closing = AppFixture.SaveScreenshot(window, $"popup-closing-{menu}-{scaling}");
                AssertSameWithin(open, closing, new Rect(place!.Value, size).Deflate(16) * scaling);
                picture.Transitions = transitions;
            }

            await Settle(() => !Pictures(window).Any());
        }

        window.Close();
    });

    [Fact]
    public Task A_menu_closed_while_it_grows_fades_at_the_size_it_had() => Ui.Run(async () =>
    {
        var button = new Button { Content = "Open", Flyout = new MenuFlyout { Items = { new MenuItem { Header = "First" } } } };
        var window = Show(button);
        button.Flyout.ShowAt(button);
        AppFixture.Pump();
        var content = window.GetVisualDescendants().OfType<OverlayPopupHost>().Single().Presenter!.Child!;
        await Settle(() => content.Opacity > 0.2);
        double scale = content.RenderTransform!.Value.M11, opacity = content.Opacity;
        Assert.InRange(scale, 0.9, 0.999);

        button.Flyout.Hide();

        var picture = Pictures(window).Single();
        Assert.Equal(scale, picture.RenderTransform!.Value.M11, 0.03);
        Assert.True(picture.RenderTransform.Value.M11 < 1);
        Assert.True(picture.Opacity <= opacity + 0.01);
        Assert.Null(content.RenderTransform); // ready to be opened again
        await Settle(() => !Pictures(window).Any());
        window.Close();
    });

    [Fact]
    public Task A_window_closed_with_an_open_menu_leaves_nothing_behind() => Ui.Run(async () =>
    {
        var button = new Button { Content = "Open", Flyout = new MenuFlyout { Items = { new MenuItem { Header = "First" } } } };
        var window = Show(button);
        button.Flyout.ShowAt(button);
        AppFixture.Pump();
        window.Close();
        await Settle(() => !Pictures(window).Any());
    });

    /// <summary>The two screenshots show the same thing in <paramref name="area"/> (pixels), but for antialiasing.</summary>
    private static void AssertSameWithin(string first, string second, Rect area)
    {
        using var a = SkiaSharp.SKBitmap.Decode(first);
        using var b = SkiaSharp.SKBitmap.Decode(second);
        double sum = 0;
        var count = 0;
        for (var y = (int)area.Top; y < area.Bottom; y++)
        {
            for (var x = (int)area.Left; x < area.Right; x++, count++)
            {
                sum += Math.Abs(a.GetPixel(x, y).Green - b.GetPixel(x, y).Green);
            }
        }

        Assert.True(sum / count < 3, $"The picture differs from the popup by {sum / count:F1} levels on average.");
    }

    private static IEnumerable<Border> Pictures(Window window) =>
        window.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "ClosingPopup");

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
    public Task Figures_count_up_when_their_value_changes() => Ui.Run(async () =>
    {
        var figure = new StatFigure { Value = "—" };
        var window = Show(figure);

        figure.Value = "100 h";
        Assert.Equal("0", FirstRun(figure));
        await Settle(() => FirstRun(figure) == "100");
        window.Close();
    });

    [Fact]
    public Task Charts_grow_in_when_their_data_changes() => Ui.Run(async () =>
    {
        var chart = new ColumnChart { Width = 200, Height = 120 };
        var window = Show(chart);

        chart.Columns = [new ChartColumn("a", "A", [1]), new ChartColumn("b", "B", [2])];
        Assert.True(chart.Growth < 1);
        await Settle(() => chart.Growth == 1);
        window.Close();
    });

    [Fact]
    public Task A_morph_box_stretches_to_its_new_content() => Ui.Run(async () =>
    {
        var content = new Border { Width = 100, Height = 20 };
        var box = new MorphBox { Child = content, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        var window = Show(box);
        Assert.Equal(100, box.Bounds.Width);

        content.Width = 200;
        AppFixture.Pump();
        Assert.True(box.Bounds.Width < 200);
        await Settle(() => box.Bounds.Width == 200);
        window.Close();
    });

    [Fact]
    public void Scroll_edges_fade_only_where_there_is_more()
    {
        Assert.Null(ScrollFade.MaskFor(0, 100, 100));
        var below = (LinearGradientBrush)ScrollFade.MaskFor(0, 100, 300)!;
        Assert.Equal(Colors.Black, below.GradientStops[0].Color);
        Assert.Equal(Colors.Transparent, below.GradientStops[^1].Color);
        var both = (LinearGradientBrush)ScrollFade.MaskFor(50, 100, 300)!;
        Assert.Equal(Colors.Transparent, both.GradientStops[0].Color);
    }

    [Fact]
    public Task Scroll_bars_show_while_scrolling_and_float_over_the_content() => Ui.Run(async () =>
    {
        var content = new Border { Height = 400 };
        var viewer = new ScrollViewer { Height = 100, Content = content };
        var window = Show(viewer);
        var bar = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(viewer).OfType<ScrollBar>().First(b => b.Orientation == Avalonia.Layout.Orientation.Vertical);
        Assert.Equal(viewer.Bounds.Width, content.Bounds.Width);
        Assert.Equal(0, bar.Opacity);

        viewer.Offset = new Vector(0, 50);
        AppFixture.Pump();
        Assert.Contains("Scrolling", viewer.Classes);
        await Settle(() => !viewer.Classes.Contains("Scrolling"));
        window.Close();
    });

    private static Window Show(Control content)
    {
        var window = new Window { Width = 320, Height = 240, Content = content };
        MotionScope.SetForce(window, true);
        window.Show();
        AppFixture.Pump();
        return window;
    }

    private static bool IsAtRest(Visual visual) => visual.RenderTransform?.Value.IsIdentity ?? true;

    private static string? FirstRun(StatFigure figure) => (figure.Inlines?.FirstOrDefault() as Avalonia.Controls.Documents.Run)?.Text;

    private static async Task Settle(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "The entrance did not come to rest.");
            await Task.Delay(16);
            AppFixture.Pump();
        }
    }
}
