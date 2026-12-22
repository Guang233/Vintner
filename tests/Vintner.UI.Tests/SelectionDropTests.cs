using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using Vintner.Animation;
using Vintner.Controls;

namespace Vintner.UI.Tests;

/// <summary>
/// How the selection drop moves in the sidebar, where settings sits in a group of its own at the
/// bottom (docs/06-ui-design.md §6.1): it flows within a group and is handed over between groups.
/// </summary>
public sealed class SelectionDropTests
{
    private const int Library = 0;
    private const int Steam = 2;
    private const int Settings = 3;

    [Fact]
    public Task The_drop_flows_within_a_group() => Ui.Run(() =>
    {
        var (window, list, drop) = ShowSidebar(Library);

        Select(list, Steam);
        drop.Advance(0.1);

        Assert.True(drop.Current!.Value.Height > Bounds(list, Steam, drop).Height + 10, $"height {drop.Current.Value.Height}");
        window.Close();
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(Steam, Settings, -1)]
    [InlineData(Settings, Library, 1)]
    public Task The_drop_arrives_in_another_group_from_the_side_it_came_from(int from, int to, int side) => Ui.Run(() =>
    {
        var (window, list, drop) = ShowSidebar(from);
        var target = Bounds(list, to, drop);

        Select(list, to);

        Assert.True(drop.IsMoving);
        Assert.Equal(side, Math.Sign(drop.Current!.Value.Center.Y - target.Center.Y));
        for (var frame = 0; frame < 60; frame++)
        {
            // Never further away than a nudge, and never stretched or squashed on the way.
            Assert.InRange(drop.Current!.Value.Center.Y, target.Center.Y - 10, target.Center.Y + 10);
            Assert.InRange(drop.Current.Value.Height, target.Height * 0.85, target.Height * 1.05);
            drop.Advance(1 / 60.0);
        }

        Assert.Equal(target.Y, drop.Current!.Value.Y, 1);
        Assert.Equal(target.Height, drop.Current.Value.Height, 1);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_drop_fades_out_in_the_group_it_leaves() => Ui.Run(() =>
    {
        var (window, list, drop) = ShowSidebar(Library);
        var left = Bounds(list, Library, window).Center;
        var between = new Point(left.X, window.Height / 2);
        var selected = PixelAt(window, left);
        var empty = PixelAt(window, between);
        Assert.NotEqual(empty, selected);

        drop.ManualFrames = true;
        Select(list, Settings);
        drop.Advance(0.04);
        drop.InvalidateVisual();
        var fading = PixelAt(window, left);
        Assert.NotEqual(selected, fading);
        Assert.NotEqual(empty, fading);
        Assert.Equal(empty, PixelAt(window, between));

        drop.Advance(1);
        drop.InvalidateVisual();
        Assert.Equal(empty, PixelAt(window, left));
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task With_reduced_motion_the_drop_is_in_the_other_group_at_once() => Ui.Run(() =>
    {
        var (window, list, drop) = ShowSidebar(Library);
        Motion.Reduced = true;
        try
        {
            Select(list, Settings);
            Assert.False(drop.IsMoving);
            Assert.Equal(Bounds(list, Settings, drop), drop.Current);
        }
        finally
        {
            Motion.Reduced = false;
            window.Close();
        }

        return Task.CompletedTask;
    });

    private static (Window Window, ListBox List, SelectionDrop Drop) ShowSidebar(int selected)
    {
        var list = new ListBox
        {
            Classes = { "Sidebar" },
            ItemsSource = new List<string> { "Library", "Statistics", "Steam", "Settings" },
            SelectedIndex = selected,
        };
        var window = new Window { Width = 220, Height = 600, Background = Brushes.White, Content = list };
        window.Show();
        AppFixture.Pump();
        return (window, list, list.GetVisualDescendants().OfType<SelectionDrop>().Single());
    }

    /// <summary>Selects an item and lays out, without rendering: only <see cref="SelectionDrop.Advance"/> moves the drop on.</summary>
    private static void Select(ListBox list, int index)
    {
        list.SelectedIndex = index;
        list.UpdateLayout();
    }

    private static Rect Bounds(ListBox list, int index, Visual relativeTo)
    {
        var item = list.ContainerFromIndex(index)!;
        return new Rect(item.TranslatePoint(default, relativeTo)!.Value, item.Bounds.Size);
    }

    private static int PixelAt(Window window, Point point)
    {
        foreach (var drop in window.GetVisualDescendants().OfType<SelectionDrop>())
        {
            drop.InvalidateVisual();
        }

        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered.");
        using var pixels = frame.Lock();
        return Marshal.ReadInt32(pixels.Address, (int)point.Y * pixels.RowBytes + (int)point.X * 4);
    }
}
