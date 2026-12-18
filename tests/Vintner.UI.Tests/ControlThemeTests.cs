using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Material.Icons;
using Material.Icons.Avalonia;
using Vintner.Controls;

namespace Vintner.UI.Tests;

/// <summary>
/// The redesigned control themes (src/Vintner/Themes): a gallery screenshot per theme to compare
/// with the Figma components, plus checks of the parts the controls' code depends on.
/// </summary>
public sealed class ControlThemeTests
{
    private static Window ShowGallery(ThemeVariant theme)
    {
        static Button Button(string text, params string[] classes)
        {
            var button = new Button { Content = text };
            button.Classes.AddRange(classes);
            return button;
        }

        static Button IconButton(MaterialIconKind kind, params string[] classes)
        {
            var button = new Button { Content = new MaterialIcon { Kind = kind } };
            button.Classes.Add("Icon");
            button.Classes.AddRange(classes);
            return button;
        }

        static StackPanel Row(params Control[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row.Children.AddRange(children);
            return row;
        }

        var disabled = Button("Disabled", "Primary");
        disabled.IsEnabled = false;
        var content = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = "Buttons", Classes = { "Title2" } },
                Row(Button("Primary", "Primary"), Button("Secondary"), Button("Ghost", "Ghost"), Button("Danger", "Danger"), disabled),
                Row(Button("Small", "Primary", "Small"), Button("Small", "Small"), Button("Small", "Ghost", "Small"),
                    IconButton(MaterialIconKind.DotsHorizontal), IconButton(MaterialIconKind.Close, "Small")),
                new TextBlock { Text = "Toggles", Classes = { "Title2" } },
                Row(new ToggleSwitch { IsChecked = true }, new ToggleSwitch { IsChecked = false }, new ToggleSwitch { IsChecked = true, IsEnabled = false }),
                new TextBlock { Text = "Text fields", Classes = { "Title2" } },
                Row(
                    new TextBox { Width = 260, PlaceholderText = "Search the library", InnerLeftContent = new MaterialIcon { Kind = MaterialIconKind.Magnify, Width = 16, Height = 16 } },
                    new TextBox { Width = 260, Text = "Summer Pockets" }),
                new TextBox { Width = 532, Height = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = "Multi-line text uses a rounded rectangle instead of a pill." },
                new Island
                {
                    Content = new StackPanel
                    {
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock { Text = "Island", Classes = { "Title3" } },
                            new TextBlock { Text = "Grouped controls float on an elevated surface.", Classes = { "Callout", "Secondary" } },
                        },
                    },
                },
            },
        };

        var window = new Window
        {
            Width = 760,
            Height = 620,
            RequestedThemeVariant = theme,
            Content = new Border { Background = Brushes.Transparent, Padding = new Thickness(32), Child = content },
        };
        window.Bind(TemplatedControl.BackgroundProperty, window.GetResourceObservable("VtBgApp"));
        window.Show();
        AppFixture.Pump();
        return window;
    }

    [Fact]
    public Task Control_gallery_renders_in_light_and_dark() => Ui.Run(() =>
    {
        foreach (var (theme, name) in new[] { (ThemeVariant.Light, "controls-light"), (ThemeVariant.Dark, "controls-dark") })
        {
            var window = ShowGallery(theme);
            AppFixture.SaveScreenshot(window, name);

            var primary = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("Primary"));
            Assert.True(primary.TryFindResource("VtAccentDefault", theme, out var accent));
            Assert.Equal(((ISolidColorBrush)accent!).Color, ((ISolidColorBrush)primary.Background!).Color);
            window.Close();
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Toggle_knob_travels_to_the_checked_side() => Ui.Run(async () =>
    {
        var toggle = new ToggleSwitch { IsChecked = false };
        var window = new Window { Width = 200, Height = 100, Content = toggle };
        window.Show();
        AppFixture.Pump();

        var knob = toggle.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "PART_MovingKnobs");
        Assert.Equal(0, Canvas.GetLeft(knob));

        toggle.IsChecked = true;
        AppFixture.Pump();
        Assert.InRange(Canvas.GetLeft(knob), 0, 21.9); // animating on the bouncy spring

        // Transitions follow wall-clock time: wait past the spring's settle time (about 820 ms).
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        AppFixture.Pump();

        // 52 px track, 2 px inset on both sides, 26 px knob.
        Assert.Equal(22, Canvas.GetLeft(knob));
        Assert.Equal(new Size(52, 30), toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Track").Bounds.Size);
        window.Close();
    });

    [Fact]
    public Task Text_box_keeps_its_text_presenter_and_placeholder() => Ui.Run(() =>
    {
        var box = new TextBox { PlaceholderText = "Search", Width = 200 };
        var window = new Window { Width = 300, Height = 100, Content = box };
        window.Show();
        AppFixture.Pump();

        var placeholder = box.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Placeholder");
        Assert.True(placeholder.IsVisible);
        Assert.Single(box.GetVisualDescendants().OfType<TextPresenter>());

        box.Text = "Atri";
        AppFixture.Pump();
        Assert.False(placeholder.IsVisible);

        // A font set on the text box reaches the text (launch options use a monospace font).
        box.FontFamily = new FontFamily("monospace");
        AppFixture.Pump();
        Assert.Equal("monospace", box.GetVisualDescendants().OfType<TextPresenter>().Single().FontFamily.Name);
        window.Close();
        return Task.CompletedTask;
    });
}
