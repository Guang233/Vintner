using Vintner.Core.Games;
using Vintner.Core.Statistics;

namespace Vintner.Core.Tests.Statistics;

public class PlaytimeStatisticsTests
{
    /// <summary>UTC+9 without daylight saving, so results do not depend on the machine.</summary>
    private static readonly TimeZoneInfo Tokyo = TimeZoneInfo.CreateCustomTimeZone("Test/Tokyo", TimeSpan.FromHours(9), "Tokyo", "Tokyo");

    private static readonly DateOnly Today = new(2026, 12, 10); // Thursday

    private static Game NewGame(string title, GameKind kind = GameKind.Native, PlayStatus status = PlayStatus.Playing, params string[] tags) =>
        new() { Title = title, Kind = kind, Status = status, Tags = [.. tags] };

    /// <summary>A session starting at a local (Tokyo) time.</summary>
    private static PlaySession Session(Game game, DateTime localStart, TimeSpan wall, TimeSpan? played = null, SessionSource source = SessionSource.Tracked)
    {
        var start = new DateTimeOffset(localStart, TimeSpan.FromHours(9));
        return new PlaySession
        {
            GameId = game.Id,
            StartedAt = start,
            EndedAt = start + wall,
            LastHeartbeatAt = start + wall,
            DurationSeconds = (long)(played ?? wall).TotalSeconds,
            Source = source,
            State = SessionState.Completed,
        };
    }

    private static PlaytimeReport Build(IReadOnlyList<Game> games, IReadOnlyList<PlaySession> sessions, StatsRange range = StatsRange.Month, PlaytimeMode steamMode = PlaytimeMode.Both)
    {
        var first = sessions.Count == 0 ? (DateOnly?)null : sessions.Min(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.StartedAt, Tokyo).DateTime));
        var period = StatsPeriod.For(range, Today, DayOfWeek.Monday, first);
        return PlaytimeCalculator.Build(games, sessions, period, range == StatsRange.All, steamMode, Tokyo, DayOfWeek.Monday, Today);
    }

    [Fact]
    public void Periods_follow_the_calendar_and_first_day_of_week()
    {
        Assert.Equal(new StatsPeriod(new(2026, 12, 7), new(2026, 12, 13)), StatsPeriod.For(StatsRange.Week, Today, DayOfWeek.Monday, null));
        Assert.Equal(new StatsPeriod(new(2026, 12, 6), new(2026, 12, 12)), StatsPeriod.For(StatsRange.Week, Today, DayOfWeek.Sunday, null));
        Assert.Equal(new StatsPeriod(new(2026, 12, 1), new(2026, 12, 31)), StatsPeriod.For(StatsRange.Month, Today, DayOfWeek.Monday, null));
        Assert.Equal(new StatsPeriod(new(2026, 1, 1), new(2026, 12, 31)), StatsPeriod.For(StatsRange.Year, Today, DayOfWeek.Monday, null));
        Assert.Equal(new StatsPeriod(new(2024, 3, 1), Today), StatsPeriod.For(StatsRange.All, Today, DayOfWeek.Monday, new(2024, 3, 1)));
        Assert.Equal(new StatsPeriod(Today, Today), StatsPeriod.For(StatsRange.All, Today, DayOfWeek.Monday, null));
    }

    [Fact]
    public void Session_across_midnight_counts_for_both_days_and_hours()
    {
        var game = NewGame("Night");
        var report = Build([game], [Session(game, new(2026, 12, 8, 23, 30, 0), TimeSpan.FromHours(1))]);

        var trend = report.Trend.ToDictionary(b => b.Start, b => b.TotalSeconds);
        Assert.Equal(31, report.Trend.Count);
        Assert.Equal(TrendUnit.Day, report.TrendUnit);
        Assert.Equal(1800, trend[new(2026, 12, 8)]);
        Assert.Equal(1800, trend[new(2026, 12, 9)]);
        Assert.Equal(1800, report.HourOfWeek[(1 * 24) + 23]); // Tuesday 23:00
        Assert.Equal(1800, report.HourOfWeek[(2 * 24) + 0]);  // Wednesday 00:00
        Assert.Equal(3600, report.TotalSeconds);
        Assert.Equal(1, report.SessionCount);
        Assert.Equal(2, report.PlayDays);
    }

    [Fact]
    public void Suspended_time_is_spread_over_the_session()
    {
        var game = NewGame("Sleepy");
        var report = Build([game], [Session(game, new(2026, 12, 9, 10, 0, 0), TimeSpan.FromHours(2), played: TimeSpan.FromHours(1))]);

        Assert.Equal(1800, report.HourOfWeek[(2 * 24) + 10]);
        Assert.Equal(1800, report.HourOfWeek[(2 * 24) + 11]);
        Assert.Equal(3600, report.TotalSeconds);
        Assert.Equal(3600, report.LongestSession!.Seconds);
    }

    [Fact]
    public void Steam_time_before_snapshots_is_unknown_and_only_in_all_time()
    {
        var steam = NewGame("Celeste", GameKind.Steam);
        steam.SteamPlaytimeMinutes = 600;
        var vintnerOnly = NewGame("Portal", GameKind.Steam);
        vintnerOnly.SteamPlaytimeMinutes = 300;
        vintnerOnly.PlaytimeMode = PlaytimeMode.Vintner;
        PlaySession[] sessions =
        [
            Session(steam, new(2026, 12, 9, 20, 0, 0), TimeSpan.FromHours(1)),
            Session(steam, new(2026, 12, 9, 22, 0, 0), TimeSpan.FromHours(1), source: SessionSource.SteamDelta),
            Session(vintnerOnly, new(2026, 12, 9, 12, 0, 0), TimeSpan.FromHours(1)),
            Session(vintnerOnly, new(2026, 12, 9, 14, 0, 0), TimeSpan.FromHours(1), source: SessionSource.SteamDelta),
        ];

        var all = Build([steam, vintnerOnly], sessions, StatsRange.All);
        Assert.Equal(8 * 3600, all.UnknownSeconds);
        Assert.Equal((10 + 1) * 3600, all.TotalSeconds);
        Assert.Equal([("Celeste", 10 * 3600L), ("Portal", 3600L)], all.Ranking.Select(g => (g.Title, g.Seconds)));
        Assert.Equal(3 * 3600, all.Trend.Sum(b => b.TotalSeconds));

        var month = Build([steam, vintnerOnly], sessions);
        Assert.Equal(0, month.UnknownSeconds);
        Assert.Equal(3 * 3600, month.TotalSeconds);
    }

    [Fact]
    public void Trend_stacks_the_top_games_and_folds_the_rest()
    {
        var games = Enumerable.Range(1, 6).Select(i => NewGame("Game " + i)).ToList();
        var sessions = games.Select((g, i) => Session(g, new(2026, 12, 2, 10, 0, 0), TimeSpan.FromMinutes(10 * (i + 1)))).ToList();

        var report = Build(games, sessions);

        Assert.Equal(["Game 6", "Game 5", "Game 4", "Game 3"], report.TrendGames.Select(g => g.Title));
        var day = report.Trend.Single(b => b.Start == new DateOnly(2026, 12, 2));
        Assert.Equal(5, day.Segments.Count);
        Assert.Null(day.Segments[^1].GameId);
        Assert.Equal((10 + 20) * 60, day.Segments[^1].Seconds);
        Assert.Equal(6, report.Ranking.Count);
    }

    [Fact]
    public void Longer_periods_use_wider_bars()
    {
        var game = NewGame("Long");
        var report = Build([game], [Session(game, new(2026, 3, 15, 10, 0, 0), TimeSpan.FromHours(1))], StatsRange.Year);

        Assert.Equal(TrendUnit.Month, report.TrendUnit);
        Assert.Equal(12, report.Trend.Count);
        Assert.Equal(3600, report.Trend[2].TotalSeconds);
        Assert.Equal(TrendUnit.Week, PlaytimeCalculator.UnitFor(new StatsPeriod(new(2026, 1, 1), new(2026, 3, 1))));
        Assert.Equal(TrendUnit.Year, PlaytimeCalculator.UnitFor(new StatsPeriod(new(2020, 1, 1), Today)));
    }

    [Fact]
    public void Streaks_count_consecutive_days()
    {
        var game = NewGame("Daily");
        DateTime[] days = [new(2026, 12, 1), new(2026, 12, 2), new(2026, 12, 3), new(2026, 12, 8), new(2026, 12, 9)];
        var sessions = days.Select(d => Session(game, d.AddHours(20), TimeSpan.FromMinutes(30))).ToList();

        var report = Build([game], sessions);

        Assert.Equal(2, report.CurrentStreak); // yesterday and the day before; today not played yet
        Assert.Equal(3, report.LongestStreak);
        Assert.Equal(5, report.PlayDays);
        Assert.Equal(5 * 1800 / 10, report.AverageSecondsPerDay); // 10 days of December so far
    }

    [Fact]
    public void A_few_seconds_after_midnight_do_not_make_a_play_day()
    {
        var game = NewGame("Late");
        var report = Build([game], [Session(game, new(2026, 12, 9, 23, 0, 0), TimeSpan.FromMinutes(60.5))]);

        Assert.Equal(1, report.PlayDays);
        Assert.Equal(1, report.CurrentStreak);
    }

    [Fact]
    public void Shares_by_status_and_tag()
    {
        var a = NewGame("A", status: PlayStatus.Completed, tags: ["ADV", "Romance"]);
        var b = NewGame("B", status: PlayStatus.Playing, tags: ["ADV"]);
        var report = Build([a, b], [Session(a, new(2026, 12, 3, 10, 0, 0), TimeSpan.FromHours(2)), Session(b, new(2026, 12, 4, 10, 0, 0), TimeSpan.FromHours(1))]);

        Assert.Equal([("Completed", 7200L), ("Playing", 3600L)], report.ByStatus.Select(c => (c.Key, c.Seconds)));
        Assert.Equal([("ADV", 10800L), ("Romance", 7200L)], report.ByTag.Select(c => (c.Key, c.Seconds)));
    }

    [Fact]
    public void Running_sessions_and_unknown_games_are_ignored()
    {
        var game = NewGame("Live");
        var running = Session(game, new(2026, 12, 9, 10, 0, 0), TimeSpan.FromHours(1));
        running.State = SessionState.Running;
        var orphan = Session(NewGame("Removed"), new(2026, 12, 9, 10, 0, 0), TimeSpan.FromHours(1));

        var report = Build([game], [running, orphan]);

        Assert.True(report.IsEmpty);
        Assert.Empty(report.Ranking);
        Assert.Null(report.LongestSession);
    }

    [Fact]
    public void Calendar_covers_53_weeks_regardless_of_period()
    {
        var game = NewGame("Old");
        var report = Build([game], [Session(game, new(2026, 2, 1, 10, 0, 0), TimeSpan.FromHours(1))], StatsRange.Week);

        Assert.Equal(new DateOnly(2025, 12, 8), report.CalendarPeriod.From);
        Assert.Equal(Today, report.CalendarPeriod.To);
        Assert.Equal(3600, report.Calendar[new DateOnly(2026, 2, 1)]);
        Assert.True(report.IsEmpty);
    }

    [Fact]
    public void Game_report_accumulates_from_unknown_steam_time()
    {
        var game = NewGame("Celeste", GameKind.Steam);
        game.SteamPlaytimeMinutes = 180;
        PlaySession[] sessions =
        [
            Session(game, new(2026, 12, 1, 20, 0, 0), TimeSpan.FromHours(1)),
            Session(game, new(2026, 12, 3, 20, 0, 0), TimeSpan.FromMinutes(30)),
        ];

        var report = PlaytimeCalculator.BuildForGame(game, sessions, PlaytimeMode.Steam, Tokyo);

        Assert.Equal(180 * 60, report.TotalSeconds);
        Assert.Equal(90 * 60, report.UnknownSeconds);
        Assert.Equal([(new DateOnly(2026, 12, 1), 150 * 60L), (new DateOnly(2026, 12, 3), 180 * 60L)], report.Cumulative);
        Assert.Equal(2, report.SessionCount);
        Assert.Equal(45 * 60, report.AverageSessionSeconds);
        Assert.Equal(3600, report.LongestSessionSeconds);
        Assert.Equal(sessions[0].StartedAt, report.FirstPlayed);
    }
}
