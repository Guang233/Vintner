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
            Avalonia.Automation.AutomationProperties.SetName(button, kind.ToString());
            return button;
        }

        static StackPanel Row(params Control[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row.Children.AddRange(children);
            return row;
        }

        static Border Badge(string text, string? tone = null)
        {
            var badge = new Border { Child = new TextBlock { Text = text }, Classes = { "Badge" } };
            if (tone is not null)
            {
                badge.Classes.Add(tone);
            }

            return badge;
        }

        static ListBox Segmented(string @class, int selected, params string[] items) =>
            new() { Classes = { @class }, ItemsSource = items, SelectedIndex = selected };

        var disabled = Button("Disabled", "Primary");
        disabled.IsEnabled = false;
        var rows = new ListBox { Width = 360, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new List<string> { "Summer Pockets", "Atri", "Sanoba Witch" }, SelectedIndex = 1 };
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
                new TextBox { Width = 532, Height = 80, HorizontalAlignment = HorizontalAlignment.Left, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = "Multi-line text uses a rounded rectangle instead of a pill." },
                new TextBlock { Text = "Selection", Classes = { "Title2" } },
                Row(
                    new ComboBox { Width = 200, ItemsSource = new List<string> { "Recently played", "Title" }, SelectedIndex = 0 },
                    new ComboBox { Width = 200, PlaceholderText = "Choose a runner" },
                    new CheckBox { Content = "Checked", IsChecked = true },
                    new CheckBox { Content = "Off", IsChecked = false },
                    new CheckBox { IsThreeState = true, IsChecked = null, [Avalonia.Automation.AutomationProperties.NameProperty] = "Mixed" }),
                Row(
                    new RadioButton { Content = "Manual", GroupName = "g", IsChecked = true },
                    new RadioButton { Content = "Smart", GroupName = "g" },
                    new SplitButton { Content = "Add game" }),
                Row(
                    Segmented("Segmented", 0, "All", "Favorites", "Recently played"),
                    new TabStrip { ItemsSource = new List<string> { "Overview", "Settings", "Logs" }, SelectedIndex = 1 }),
                Segmented("Chips", 1, "Visual novel", "Installed", "Steam"),
                rows,
                Row(
                    new ProgressBar { Width = 200, Value = 45 },
                    new ProgressBar { Width = 200, IsIndeterminate = true },
                    Badge("BADGE"), Badge("NEW", "Accent"), Badge("OK", "Success"), Badge("WAIT", "Warning"),
                    Badge("MISSING", "Danger"), Badge("INFO", "Info"), Badge("PROTON", "Solid")),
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
            Width = 860,
            Height = 1040,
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

            // Vintner's own templates apply.
            var all = window.GetVisualDescendants().ToList();
            Assert.All(all.OfType<CheckBox>(), c => Assert.Contains(c.GetVisualDescendants(), v => v is Border { Name: "Box" }));
            Assert.All(all.OfType<RadioButton>(), r => Assert.Contains(r.GetVisualDescendants(), v => v is Border { Name: "Box" }));
            Assert.All(all.OfType<ComboBox>(), c => Assert.Contains(c.GetVisualDescendants(), v => v is MaterialIcon { Name: "Chevron" }));
            Assert.All(all.OfType<ListBox>(), l => Assert.Single(l.GetVisualDescendants().OfType<SelectionDrop>()));
            window.Close();
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Popups_selectable_text_and_validation_messages_have_a_look() => Ui.Run(() =>
    {
        var combo = new ComboBox { ItemsSource = new List<string> { "One", "Two" }, SelectedIndex = 0 };
        var field = new TextBox { Text = "abc" };
        var text = new SelectableTextBlock { Text = "Selectable" };
        var window = new Window { Width = 400, Height = 300, Content = new StackPanel { Spacing = 12, Children = { combo, field, text } } };
        window.Show();
        DataValidationErrors.SetError(field, new InvalidOperationException("Not a number"));
        AppFixture.Pump();
        Assert.Contains("Not a number", AppFixture.VisibleTexts(window));

        combo.IsDropDownOpen = true;
        AppFixture.Pump();
        Assert.True(((Control)combo.ContainerFromIndex(1)!).Bounds.Height > 20);
        AppFixture.AssertControlsHaveTemplates(TopLevel.GetTopLevel(combo.ContainerFromIndex(1)!)!, "drop-down");
        combo.IsDropDownOpen = false;

        text.SelectAll();
        var menu = Assert.IsType<MenuFlyout>(text.ContextFlyout);
        menu.ShowAt(text);
        AppFixture.Pump();
        var item = menu.Items.OfType<MenuItem>().Single();
        Assert.True(item.Bounds.Height > 20);
        AppFixture.AssertControlsHaveTemplates(TopLevel.GetTopLevel(item)!, "menu");
        AppFixture.AssertControlsHaveTemplates(window, "window");
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Selection_drop_stretches_over_the_new_item_then_settles_on_it() => Ui.Run(() =>
    {
        var list = new ListBox { Classes = { "Segmented" }, ItemsSource = new List<string> { "All", "Favorites", "Recently played" }, SelectedIndex = 0 };
        var window = new Window { Width = 400, Height = 100, Content = list };
        window.Show();
        AppFixture.Pump();

        var drop = list.GetVisualDescendants().OfType<SelectionDrop>().SingleOrDefault()
            ?? throw new InvalidOperationException(string.Join(" > ", list.GetVisualDescendants().Select(v => v.GetType().Name + "#" + (v as StyledElement)?.Name)) + " theme=" + (list.Theme is null ? "null" : list.Theme.GetHashCode()) + " ct=" + list.Classes.Count);
        Rect Bounds(int index)
        {
            var item = (Control)list.ContainerFromIndex(index)!;
            return new Rect(item.TranslatePoint(default, drop)!.Value, item.Bounds.Size);
        }

        Assert.Equal(Bounds(0), drop.Current);

        list.SelectedIndex = 2;
        AppFixture.Pump();
        Assert.True(drop.IsMoving);

        // The leading edge (snappy) runs ahead of the trailing one (bouncy): the drop is longer
        // than either item while it travels.
        drop.Advance(0.12);
        var moving = drop.Current!.Value;
        Assert.True(moving.Width > Math.Max(Bounds(0).Width, Bounds(2).Width), $"width {moving.Width}");

        drop.Advance(2);
        var settled = drop.Current!.Value;
        Assert.Equal(Bounds(2).X, settled.X, 1);
        Assert.Equal(Bounds(2).Right, settled.Right, 1);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Toasts_stack_with_the_newest_in_front() => Ui.Run(async () =>
    {
        foreach (var (theme, name) in new[] { (ThemeVariant.Light, "toasts-light"), (ThemeVariant.Dark, "toasts-dark") })
        {
            var manager = new Vintner.Services.Shell.ToastManager();
            var host = new ToastHost { Manager = manager, Margin = new Thickness(0, 0, 0, 28) };
            var window = new Window { Width = 640, Height = 360, RequestedThemeVariant = theme, Content = host };
            window.Bind(TemplatedControl.BackgroundProperty, window.GetResourceObservable("VtBgApp"));
            window.Show();

            manager.Show(Vintner.Services.Shell.ToastKind.Success, "Imported 2 games");
            manager.Show(Vintner.Services.Shell.ToastKind.Warning, "Steam is not running", "Start Steam to launch Steam games.");
            manager.Show(Vintner.Services.Shell.ToastKind.Error, "Launch failed", "d3dx9_43.dll is missing",
                [new("Details", () => { }), new("View log", () => { })]);

            // The stack settles on the bouncy spring (about 820 ms, wall-clock time).
            await Task.Delay(1000, TestContext.Current.CancellationToken);
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            AppFixture.Pump();
            AppFixture.SaveScreenshot(window, name);

            var views = host.Children.OfType<Vintner.Views.Shell.ToastView>().ToList();
            Assert.Equal(3, views.Count);
            Assert.Equal("Launch failed", ((Vintner.Services.Shell.ToastViewModel)views[^1].DataContext!).Title);
            Assert.True(views[^1].IsHitTestVisible);
            Assert.False(views[0].IsHitTestVisible); // only the front toast takes clicks

            manager.Toasts[^1].Dismiss();
            Assert.Equal(0, manager.Toasts[^1].Depth);
            window.Close();
        }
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

    [Fact]
    public Task Fields_in_dialogs_leave_room_for_their_focus_ring() => Ui.Run(() =>
    {
        // Without a view model every part of a dialog shows at once, also those rarely seen.
        var dialogs = typeof(Vintner.Views.MainWindow).Assembly.GetTypes()
            .Where(t => t.Namespace == "Vintner.Views.Dialogs" && t.IsSubclassOf(typeof(UserControl)));
        foreach (var type in dialogs)
        {
            var window = new Window { Width = 900, Height = 1400, Content = Activator.CreateInstance(type) };
            window.Show();
            AppFixture.Pump();
            AppFixture.AssertFieldsHaveRoom(window, type.Name);
            window.Close();
        }

        return Task.CompletedTask;
    });
}
