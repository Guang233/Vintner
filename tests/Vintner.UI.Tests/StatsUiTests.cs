using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Controls.Charts;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Settings;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>The play time dashboard with a year of sessions.</summary>
public sealed class StatsUiTests
{
    private static readonly (string Title, PlayStatus Status, string[] Tags, double Weight)[] Games =
    [
        ("サクラノ詩", PlayStatus.Completed, ["ADV", "Visual Novel"], 5),
        ("魔法使之夜", PlayStatus.Playing, ["ADV", "Visual Novel"], 4),
        ("Hollow Knight", PlayStatus.Playing, ["Metroidvania"], 3),
        ("Celeste", PlayStatus.Completed, ["Platformer"], 2),
        ("STEINS;GATE", PlayStatus.OnHold, ["ADV", "Visual Novel", "Sci-Fi"], 1.5),
        ("Stardew Valley", PlayStatus.Abandoned, ["Simulation"], 1),
    ];

    /// <summary>A year of evening/weekend-heavy sessions, deterministic.</summary>
    internal static async Task<List<Game>> SeedAsync(AppFixture app)
    {
        var games = new List<Game>();
        foreach (var (title, status, tags, _) in Games)
        {
            var game = await app.AddScriptGameAsync(title);
            game.Status = status;
            game.Tags = [.. tags];
            await app.Services.GetRequiredService<LibraryService>().UpdateAsync(game);
            games.Add(game);
        }

        var random = new Random(7);
        var repository = app.Services.GetRequiredService<IPlaySessionRepository>();
        var today = DateTime.Today;
        var total = Games.Sum(g => g.Weight);
        for (var daysAgo = 330; daysAgo >= 0; daysAgo--)
        {
            var day = today.AddDays(-daysAgo);
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            if (random.NextDouble() > (weekend ? 0.8 : 0.45) && daysAgo > 3)
            {
                continue;
            }

            // Later in the year the visual novels take over.
            var pick = random.NextDouble() * total;
            var index = 0;
            while (pick > Games[index].Weight)
            {
                pick -= Games[index].Weight;
                index++;
            }

            var start = new DateTimeOffset(day.AddHours(weekend ? 13 + random.Next(8) : 19 + random.Next(4)).AddMinutes(random.Next(60)));
            var minutes = 20 + random.Next(weekend ? 220 : 120);
            var session = new PlaySession
            {
                GameId = games[index].Id,
                StartedAt = start,
                EndedAt = start.AddMinutes(minutes),
                LastHeartbeatAt = start.AddMinutes(minutes),
                DurationSeconds = minutes * 60,
                State = SessionState.Completed,
            };
            if (session.EndedAt <= DateTimeOffset.Now)
            {
                await repository.CompleteAsync(session);
            }
        }

        return games;
    }

    private static async Task<(AppFixture App, MainWindow Window, StatsPageViewModel Page)> StartAsync(string language, ThemeMode theme)
    {
        var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = language, Appearance = s.Appearance with { Theme = theme, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        await SeedAsync(app);
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 1700 };
        window.Show();
        var page = app.Services.GetRequiredService<StatsPageViewModel>();
        main.ActivePage = page;
        await AppFixture.WaitUntil(() => page.IsLoaded);
        AppFixture.Pump();
        return (app, window, page);
    }

    [Fact]
    public Task Dashboard_shows_a_year_of_play() => Ui.Run(async () =>
    {
        var (app, window, page) = await StartAsync("zh-Hans", ThemeMode.Dark);
        using var _ = app;

        // All time: a year of sessions crosses New Year, so "this year" would depend on today's date.
        page.Range = 3;
        await AppFixture.WaitUntil(() => page.Report?.Period.Days > 300);
        AppFixture.Pump();

        // Hover a column to show the tooltip.
        var chart = window.GetVisualDescendants().OfType<ColumnChart>().Single();
        var target = chart.TranslatePoint(new Point(chart.Bounds.Width - 60, chart.Bounds.Height - 40), window)!.Value;
        window.MouseMove(target, RawInputModifiers.None);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "stats-all-dark-zh");

        var report = page.Report!;
        Assert.False(report.IsEmpty);
        Assert.Equal(6, report.Ranking.Count);
        Assert.Equal(PlaytimeCalculatorTrendSeries, report.TrendGames.Count);
        Assert.True(page.ShowContent);
        Assert.True(page.HasCalendar);
        var texts = AppFixture.VisibleTexts(window).ToList();
        Assert.Contains("总时长", texts);
        Assert.Contains("游玩排行", texts);
        Assert.Contains("サクラノ詩", texts);
        Assert.Contains("其他", texts);

        // The weekday × hour seed starts in the evening or the afternoon; the busiest hour is named.
        Assert.StartsWith("多在 ", page.PeakHourText);
        Assert.Contains(page.Ranking, r => r.Game is not null);

        // The table view carries the same numbers.
        page.ToggleTrendTableCommand.Execute(null);
        AppFixture.Pump();
        Assert.False(chart.IsEffectivelyVisible);
        Assert.NotEmpty(page.TrendRows);

        // Opening a game from the ranking goes to its detail page.
        page.OpenGameCommand.Execute(page.Ranking[0]);
        var main = (MainWindowViewModel)window.DataContext!;
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => main.ActivePage == library && library.Detail is not null);
        Assert.Equal(page.Ranking[0].Name, library.Detail!.Item.Title);

        // The game's sessions tab: totals and cumulative play time.
        var detail = library.Detail;
        await AppFixture.WaitUntil(() => detail.HasPlaytimeChart);
        await AppFixture.WaitUntil(() => window.GetVisualDescendants().OfType<TabControl>().Any());
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedIndex = 1; // Sessions
        AppFixture.Pump();
        var line = window.GetVisualDescendants().OfType<LineChart>().Single();
        window.MouseMove(line.TranslatePoint(new Point(line.Bounds.Width * 0.6, 60), window)!.Value, RawInputModifiers.None);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-sessions-dark-zh");
        Assert.Contains("累计时长", AppFixture.VisibleTexts(window));
        Assert.Equal(page.Report!.Ranking[0].Sessions, detail.SessionCount);
    });

    [Fact]
    public Task Sessions_can_be_added_corrected_and_deleted() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Light, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        var game = await app.AddScriptGameAsync("千恋万花");
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 900 };
        window.Show();
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        main.ActivePage = library;
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        library.Visible[0].ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail is not null && window.GetVisualDescendants().OfType<TabControl>().Any());
        window.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
        var detail = library.Detail!;
        async Task<long> TotalAsync() => (await app.Services.GetRequiredService<LibraryService>().GetAsync(game.Id))!.PlaytimeSeconds;
        Vintner.ViewModels.Dialogs.SessionDialogViewModel Dialog() => (Vintner.ViewModels.Dialogs.SessionDialogViewModel)
            window.GetVisualDescendants().OfType<Vintner.Views.Dialogs.SessionDialogView>().Single().DataContext!;

        detail.AddSessionCommand.Execute(null);
        AppFixture.Pump();
        var dialog = Dialog();
        dialog.Date = "2026-02-30";
        AppFixture.Pump();
        AppFixture.SaveDialogScreenshot(window, "dialog-session-problem-light-zh");
        Assert.False(dialog.SaveCommand.CanExecute(null));
        dialog.Date = "2026-02-20";
        dialog.Time = "20:15";
        dialog.Hours = "2";
        dialog.Minutes = "30";
        Assert.False(dialog.HasProblem);
        await dialog.SaveCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => detail.Sessions.Count == 1);
        Assert.Equal(9000, await TotalAsync());

        await AppFixture.WaitUntil(() => !window.GetVisualDescendants().OfType<Vintner.Views.Dialogs.SessionDialogView>().Any());
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-sessions-edit-light-zh");

        detail.EditSessionCommand.Execute(detail.Sessions[0]);
        AppFixture.Pump();
        dialog = Dialog();
        Assert.Equal(("2026-02-20", "20:15", "2", "30"), (dialog.Date, dialog.Time, dialog.Hours, dialog.Minutes));
        AppFixture.SaveDialogScreenshot(window, "dialog-session-edit-light-zh");
        dialog.Hours = "1";
        await dialog.SaveCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => detail.Sessions is [{ Session.DurationSeconds: 5400 }]);
        Assert.Equal(5400, await TotalAsync());

        await AppFixture.WaitUntil(() => !window.GetVisualDescendants().OfType<Vintner.Views.Dialogs.SessionDialogView>().Any());
        detail.DeleteSessionCommand.Execute(detail.Sessions[0]);
        AppFixture.Pump();
        var confirm = window.GetVisualDescendants().OfType<Vintner.Views.Dialogs.ConfirmDialogView>().Single();
        await ((Vintner.ViewModels.Dialogs.ConfirmDialogViewModel)confirm.DataContext!).ConfirmCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => detail.Sessions.Count == 0);
        Assert.Equal(0, await TotalAsync());
    });

    [Theory]
    [InlineData("2 小时 53 分钟", "2|53")]
    [InlineData("324 h 6 min", "324|6")]
    [InlineData("1,234", "1,234")]
    [InlineData("—", "—")]
    [InlineData("Games: 6", "6")]
    public void Figures_set_numbers_apart_from_units(string value, string numbers)
    {
        var parts = Vintner.Controls.StatFigure.Split(value).ToList();
        Assert.Equal(value, string.Concat(parts.Select(p => p.Text)));
        Assert.Equal(numbers, string.Join('|', parts.Where(p => p.IsNumber).Select(p => p.Text)));
    }

    private const int PlaytimeCalculatorTrendSeries = Core.Statistics.PlaytimeCalculator.TrendSeries;

    [Fact]
    public Task Dashboard_in_light_english_and_empty_week() => Ui.Run(async () =>
    {
        var (app, window, page) = await StartAsync("en", ThemeMode.Light);
        using var _ = app;

        page.Range = 3; // All time
        await AppFixture.WaitUntil(() => page.Report?.Period.Days > 300);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "stats-all-light-en");
        Assert.Contains("Total play time", AppFixture.VisibleTexts(window));
        var calendar = window.GetVisualDescendants().OfType<HeatGrid>().Last();
        var scroll = calendar.FindAncestorOfType<ScrollViewer>()!;
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        AppFixture.Pump();
        var cell = calendar.TranslatePoint(new Point(calendar.Bounds.Width - 120, 60), window)!.Value;
        window.MouseMove(cell, RawInputModifiers.None);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "stats-calendar-light-en");
        Assert.Contains("Most played", AppFixture.VisibleTexts(window));

        // A session added while the page is shown appears without leaving the page.
        var before = page.Report!.TotalSeconds;
        var game = (await app.Services.GetRequiredService<LibraryService>().GetAllAsync())[0];
        var start = DateTimeOffset.Now.AddHours(-2);
        await app.Services.GetRequiredService<IPlaySessionRepository>().CompleteAsync(new PlaySession
        {
            GameId = game.Id,
            StartedAt = start,
            EndedAt = start.AddHours(1),
            LastHeartbeatAt = start.AddHours(1),
            DurationSeconds = 3600,
            State = SessionState.Completed,
        });
        await app.Services.GetRequiredService<LibraryService>().UpdateAsync(game);
        await AppFixture.WaitUntil(() => page.Report!.TotalSeconds == before + 3600);
    });
}
