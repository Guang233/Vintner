using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Animation;
using Vintner.Controls;
using Vintner.ViewModels;
using Vintner.ViewModels.Pages;
using Vintner.ViewModels.Runtime;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>The mascot's performances (docs/06-ui-design.md §6.2).</summary>
public sealed class MascotTests
{
    private static readonly (string Name, MascotMood Mood, MascotAct Act)[] Acts =
    [
        ("hello", MascotMood.Hello, MascotActs.Hello),
        ("curious", MascotMood.Curious, MascotActs.Curious),
        ("searching", MascotMood.Searching, MascotActs.Searching),
        ("happy", MascotMood.Happy, MascotActs.Happy),
        ("waiting", MascotMood.Waiting, MascotActs.Waiting),
        ("peeking", MascotMood.Peeking, MascotActs.Peeking),
        ("sleepy", MascotMood.Sleepy, MascotActs.Sleepy),
        ("somersault", MascotMood.Hello, MascotActs.Somersault),
        ("startled", MascotMood.Hello, MascotActs.Startled),
        ("startled from sleep", MascotMood.Sleepy, MascotActs.Startled),
        ("duck", MascotMood.Peeking, MascotActs.Duck),
        ("dizzy", MascotMood.Hello, MascotActs.Dizzy),
        ("poked", MascotMood.Hello, MascotActs.Poked),
        ("blinks", MascotMood.Hello, MascotActs.Blinks),
    ];

    [Fact]
    public void Acts_start_and_end_at_rest_and_never_jump()
    {
        foreach (var (name, mood, act) in Acts)
        {
            var rest = Mascot.RestOf(mood);
            Assert.Equal(rest, act.PoseAt(0, rest, rest));
            Assert.Equal(rest, act.PoseAt(act.Seconds, rest, rest));

            var last = rest;
            for (var t = 0.0; t <= act.Seconds + 0.02; t += 1 / 60d)
            {
                var pose = act.PoseAt(t, rest, rest);
                Assert.True(Math.Abs(pose.Hop - last.Hop) < 18, $"{name} jumps at {t:0.00} s");
                Assert.True(Math.Abs(pose.Bend - last.Bend) < 8, $"{name} bends too fast at {t:0.00} s");
                Assert.True(Math.IEEERemainder(pose.Turn - last.Turn, 360) is > -16 and < 16, $"{name} turns too fast at {t:0.00} s");
                Assert.True(Math.Abs(pose.LookX - last.LookX) < 5, $"{name} looks away too fast at {t:0.00} s");
                Assert.InRange(pose.Stretch, 0.7, 1.2);
                last = pose;
            }
        }
    }

    [Fact]
    public Task Performs_when_shown_laughs_when_clicked_and_rests() => Ui.Run(async () =>
    {
        var mascot = new Mascot { Width = 120, Height = 120 };
        var page = new Panel { IsVisible = false, Children = { mascot } };
        var window = new Window { Width = 240, Height = 240, Content = page };
        MotionScope.SetForce(window, true);
        window.Show();
        AppFixture.Pump();
        Assert.False(mascot.IsPerforming);

        page.IsVisible = true;
        Assert.True(mascot.IsPerforming);
        await AppFixture.WaitUntil(() => Tick() && mascot.Pose.Hop > 5);

        window.MouseDown(new Point(120, 130), MouseButton.Left);
        window.MouseUp(new Point(120, 130), MouseButton.Left);
        await AppFixture.WaitUntil(() => Tick() && mascot.Pose.Smile > 0.9);
        await AppFixture.WaitUntil(() => Tick() && !mascot.IsPerforming);
        Assert.Equal(Mascot.RestOf(MascotMood.Hello), mascot.Pose);

        page.IsVisible = false;
        page.IsVisible = true;
        Assert.True(mascot.IsPerforming);
        page.IsVisible = false;
        Assert.False(mascot.IsPerforming);
        window.Close();

        static bool Tick()
        {
            AppFixture.Pump();
            return true;
        }
    });

    [Fact]
    public Task Stands_still_with_reduced_motion() => Ui.Run(() =>
    {
        Motion.Reduced = true;
        try
        {
            var mascot = new Mascot { Width = 120, Height = 120, Mood = MascotMood.Curious };
            var window = new Window { Width = 240, Height = 240, Content = mascot };
            MotionScope.SetForce(window, true);
            window.Show();
            AppFixture.Pump();
            window.MouseDown(new Point(120, 130), MouseButton.Left);
            Assert.False(mascot.IsPerforming);
            Assert.Equal(Mascot.RestOf(MascotMood.Curious), mascot.Pose);
            window.Close();
        }
        finally
        {
            Motion.Reduced = false;
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Five_quick_clicks_make_it_dizzy() => Ui.Run(() =>
    {
        var mascot = new Mascot { Width = 120, Height = 120 };
        var window = new Window { Width = 240, Height = 240, Content = mascot };
        MotionScope.SetForce(window, true);
        window.Show();
        AppFixture.Pump();
        var acts = new List<MascotAct?>();
        for (var i = 0; i < 6; i++)
        {
            window.MouseDown(new Point(120, 130), MouseButton.Left);
            window.MouseUp(new Point(120, 130), MouseButton.Left);
            acts.Add(mascot.Act);
        }

        Assert.Equal([MascotActs.Poked, MascotActs.Somersault, MascotActs.Startled, MascotActs.Poked, MascotActs.Dizzy, MascotActs.Dizzy], acts);
        window.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_wine_rolls_only_while_it_is_shown() => Ui.Run(async () =>
    {
        var wave = new WineWave { Level = 80, Fill = Brushes.Purple };
        var mascot = new Mascot { Width = 80, Height = 80 };
        var hero = new WineHero { Children = { mascot, wave } };
        var window = new Window { Width = 240, Height = 240, Content = hero };
        MotionScope.SetForce(window, true);
        window.Show();
        window.Activate();
        AppFixture.Pump();
        await AppFixture.WaitUntil(() =>
        {
            AppFixture.Pump();
            return wave.Time > 0.2;
        });

        hero.IsVisible = false;
        AppFixture.Pump();
        Assert.False(hero.IsRolling);
        hero.IsVisible = true;
        Assert.True(hero.IsRolling);
        window.Close();
    });

    [Fact]
    public Task Empty_pages_show_it() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        foreach (var page in main.Pages.Where(p => p is StatsPageViewModel or SteamPageViewModel or RuntimePageViewModel))
        {
            main.ActivePage = page;
            bool Shown() => window.GetVisualDescendants().OfType<Mascot>().Any(m => m.IsEffectivelyVisible);
            for (var section = 0; section < (page is RuntimePageViewModel ? 5 : 1); section++)
            {
                if (page is RuntimePageViewModel runtime)
                {
                    runtime.SelectedTab = section;
                    AppFixture.Pump();
                    if (!Shown())
                    {
                        continue;
                    }
                }

                await AppFixture.WaitUntil(() =>
                {
                    AppFixture.Pump();
                    return Shown();
                });
                AppFixture.SaveScreenshot(window, $"empty-{page.GetType().Name.Replace("PageViewModel", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}-{section}-zh");
            }
        }

        window.Close();
    });

    /// <summary>Each act as a row of moments, to look at.</summary>
    [Fact]
    public Task Film_strip() => Ui.Run(() =>
    {
        const int moments = 14;
        Choreo.Instant = true; // the poses are set by hand
        var rows = new StackPanel { Spacing = 20, Margin = new Thickness(20) };
        foreach (var (_, mood, act) in Acts)
        {
            var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
            for (var i = 0; i < moments; i++)
            {
                row.Children.Add(new Mascot { Width = 90, Height = 90, Mood = mood, Tag = act.Seconds * i / (moments - 1) });
            }

            rows.Children.Add(row);
        }

        var window = new Window { Width = 1420, Height = 1600, Background = Brushes.White, Content = rows };
        window.Show();
        AppFixture.Pump();
        for (var r = 0; r < Acts.Length; r++)
        {
            foreach (var mascot in ((Panel)rows.Children[r]).Children.OfType<Mascot>())
            {
                var rest = Mascot.RestOf(mascot.Mood);
                mascot.Pose = Acts[r].Act.PoseAt((double)mascot.Tag!, rest, rest);
            }
        }

        AppFixture.Pump();
        var hello = ((Panel)rows.Children[0]).Children.OfType<Mascot>().Select(m => m.Pose).ToList();
        Assert.Contains(hello, p => p.Hop > 5);
        AppFixture.SaveScreenshot(window, "mascot-film-strip");
        window.Close();
        return Task.CompletedTask;
    });
}
