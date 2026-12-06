using Vintner.Core.Games;
using Vintner.Core.Steam;

namespace Vintner.Core.Statistics;

/// <summary>Time ranges offered by the dashboard (docs/modules/08-playtime.md §4).</summary>
public enum StatsRange
{
    Week,
    Month,
    Year,
    All,
}

/// <summary>The width of one bar in the trend chart.</summary>
public enum TrendUnit
{
    Day,
    Week,
    Month,
    Year,
}

/// <summary>An inclusive range of local dates.</summary>
public sealed record StatsPeriod(DateOnly From, DateOnly To)
{
    public int Days => To.DayNumber - From.DayNumber + 1;

    public bool Contains(DateOnly day) => day >= From && day <= To;

    /// <summary>The calendar week, month or year containing <paramref name="today"/>, or everything up to today.</summary>
    public static StatsPeriod For(StatsRange range, DateOnly today, DayOfWeek firstDayOfWeek, DateOnly? firstPlayed) => range switch
    {
        StatsRange.Week => new StatsPeriod(StartOfWeek(today, firstDayOfWeek), StartOfWeek(today, firstDayOfWeek).AddDays(6)),
        StatsRange.Month => new StatsPeriod(new DateOnly(today.Year, today.Month, 1), new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month))),
        StatsRange.Year => new StatsPeriod(new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
        _ => new StatsPeriod(firstPlayed is { } first && first < today ? first : today, today),
    };

    public static DateOnly StartOfWeek(DateOnly day, DayOfWeek firstDayOfWeek) =>
        day.AddDays(-(((int)day.DayOfWeek - (int)firstDayOfWeek + 7) % 7));
}

/// <summary>A game's share of play time in a period.</summary>
public sealed record GameShare(Guid GameId, string Title, long Seconds, int Sessions, DateTimeOffset? LastPlayed);

/// <param name="GameId">Null for the remaining games ("other").</param>
public sealed record TrendSegment(Guid? GameId, long Seconds);

public sealed record TrendBucket(DateOnly Start, DateOnly End, IReadOnlyList<TrendSegment> Segments)
{
    public long TotalSeconds => Segments.Sum(s => s.Seconds);
}

public sealed record CategoryShare(string Key, long Seconds);

public sealed record SessionHighlight(Guid GameId, string Title, long Seconds, DateTimeOffset StartedAt);

/// <summary>Everything the dashboard shows for one period.</summary>
public sealed class PlaytimeReport
{
    public required StatsPeriod Period { get; init; }

    /// <summary>Play time in the period, including <see cref="UnknownSeconds"/>.</summary>
    public long TotalSeconds { get; init; }

    /// <summary>
    /// Steam play time from before Vintner's snapshots, which has no date
    /// (docs/modules/08-playtime.md §3). Only part of the "all time" period.
    /// </summary>
    public long UnknownSeconds { get; init; }

    /// <summary>Dated play time divided by the days of the period up to today.</summary>
    public long AverageSecondsPerDay { get; init; }

    public int GamesPlayed { get; init; }

    public int SessionCount { get; init; }

    public int PlayDays { get; init; }

    public SessionHighlight? LongestSession { get; init; }

    /// <summary>Consecutive days played up to today (or yesterday, when today has no play yet).</summary>
    public int CurrentStreak { get; init; }

    /// <summary>The longest run of consecutive days played within the period.</summary>
    public int LongestStreak { get; init; }

    public TrendUnit TrendUnit { get; init; }

    /// <summary>The games stacked separately in <see cref="Trend"/>, largest first; the rest is "other".</summary>
    public IReadOnlyList<GameShare> TrendGames { get; init; } = [];

    public IReadOnlyList<TrendBucket> Trend { get; init; } = [];

    public IReadOnlyList<GameShare> Ranking { get; init; } = [];

    public DayOfWeek FirstDayOfWeek { get; init; }

    /// <summary>Seconds by weekday (row 0 is <see cref="FirstDayOfWeek"/>) and hour: index <c>row * 24 + hour</c>.</summary>
    public IReadOnlyList<long> HourOfWeek { get; init; } = new long[7 * 24];

    /// <summary>Seconds per play status, largest first.</summary>
    public IReadOnlyList<CategoryShare> ByStatus { get; init; } = [];

    /// <summary>Seconds per tag (a game counts for each of its tags), largest first.</summary>
    public IReadOnlyList<CategoryShare> ByTag { get; init; } = [];

    /// <summary>Seconds per day for the last 53 weeks, independent of the period.</summary>
    public IReadOnlyDictionary<DateOnly, long> Calendar { get; init; } = new Dictionary<DateOnly, long>();

    public required StatsPeriod CalendarPeriod { get; init; }

    public bool IsEmpty => TotalSeconds == 0;
}

/// <summary>Statistics for one game (docs/modules/08-playtime.md §4.1, "单游戏页").</summary>
public sealed class GamePlaytimeReport
{
    public long TotalSeconds { get; init; }

    public long UnknownSeconds { get; init; }

    public int SessionCount { get; init; }

    public DateTimeOffset? FirstPlayed { get; init; }

    public DateTimeOffset? LastPlayed { get; init; }

    public long AverageSessionSeconds { get; init; }

    public long LongestSessionSeconds { get; init; }

    public int PlayDays { get; init; }

    /// <summary>Cumulative play time at the end of each day played, starting from <see cref="UnknownSeconds"/>.</summary>
    public IReadOnlyList<(DateOnly Day, long Seconds)> Cumulative { get; init; } = [];
}

/// <summary>
/// Aggregates play sessions in memory (docs/modules/08-playtime.md §2, §4.2). Sessions are split
/// across local hours, so a session that crosses midnight counts for both days; time the system
/// was suspended (wall time beyond <see cref="PlaySession.DurationSeconds"/>) is spread evenly.
/// </summary>
public static class PlaytimeCalculator
{
    /// <summary>Games stacked separately in the trend chart; the rest is "other".</summary>
    public const int TrendSeries = 4;

    private const int TagCount = 8;

    /// <summary>A day counts as played (days played, streaks) from one minute on, so a session ending just after midnight does not.</summary>
    private const double MinimumPlayDaySeconds = 60;

    public static PlaytimeReport Build(
        IReadOnlyList<Game> games,
        IReadOnlyList<PlaySession> sessions,
        StatsPeriod period,
        bool includeUnknown,
        PlaytimeMode steamMode,
        TimeZoneInfo zone,
        DayOfWeek firstDayOfWeek,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(zone);
        var byId = games.ToDictionary(g => g.Id);
        var valid = Counted(sessions, byId, steamMode).ToList();

        var perGameDay = new Dictionary<(Guid Game, DateOnly Day), double>();
        var allDays = new Dictionary<DateOnly, double>();
        var hourOfWeek = new double[7 * 24];
        foreach (var session in valid)
        {
            foreach (var (local, seconds) in Split(session, zone))
            {
                var day = DateOnly.FromDateTime(local);
                allDays[day] = allDays.GetValueOrDefault(day) + seconds;
                if (period.Contains(day))
                {
                    perGameDay[(session.GameId, day)] = perGameDay.GetValueOrDefault((session.GameId, day)) + seconds;
                    var row = ((int)local.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
                    hourOfWeek[(row * 24) + local.Hour] += seconds;
                }
            }
        }

        // Sessions belong to the period they started in.
        var started = valid.Where(s => period.Contains(LocalDay(s.StartedAt, zone))).ToList();
        var perGame = perGameDay.GroupBy(kv => kv.Key.Game).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));
        var unknown = includeUnknown ? UnknownSeconds(games, valid, steamMode) : new Dictionary<Guid, long>();

        var ranking = perGame.Keys.Union(unknown.Keys)
            .Select(id =>
            {
                var game = byId[id];
                var own = started.Where(s => s.GameId == id).ToList();
                var last = valid.Where(s => s.GameId == id).Select(s => s.EndedAt ?? s.LastHeartbeatAt).DefaultIfEmpty().Max();
                return new GameShare(id, game.Title, (long)Math.Round(perGame.GetValueOrDefault(id)) + unknown.GetValueOrDefault(id), own.Count, last == default ? null : last);
            })
            .Where(g => g.Seconds > 0)
            .OrderByDescending(g => g.Seconds)
            .ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var dated = (long)Math.Round(perGame.Values.Sum());
        var unknownTotal = unknown.Values.Sum();
        var lastCounted = today < period.To ? today : period.To;
        var elapsed = Math.Max(1, lastCounted.DayNumber - period.From.DayNumber + 1);
        var playDays = allDays.Where(kv => kv.Value >= MinimumPlayDaySeconds).Select(kv => kv.Key).ToHashSet();

        var longest = started.MaxBy(s => s.DurationSeconds);
        var trendGames = ranking
            .Select(g => new GameShare(g.GameId, g.Title, (long)Math.Round(perGame.GetValueOrDefault(g.GameId)), g.Sessions, g.LastPlayed))
            .Where(g => g.Seconds > 0)
            .OrderByDescending(g => g.Seconds)
            .Take(TrendSeries)
            .ToList();
        var unit = UnitFor(period);

        var calendarTo = today;
        var calendarFrom = StatsPeriod.StartOfWeek(today, firstDayOfWeek).AddDays(-52 * 7);
        var calendar = allDays
            .Where(kv => kv.Key >= calendarFrom && kv.Key <= calendarTo && kv.Value >= 0.5)
            .ToDictionary(kv => kv.Key, kv => (long)Math.Round(kv.Value));

        return new PlaytimeReport
        {
            Period = period,
            TotalSeconds = dated + unknownTotal,
            UnknownSeconds = unknownTotal,
            AverageSecondsPerDay = dated / elapsed,
            GamesPlayed = ranking.Count,
            SessionCount = started.Count,
            PlayDays = playDays.Count(period.Contains),
            LongestSession = longest is null ? null : new SessionHighlight(longest.GameId, byId[longest.GameId].Title, longest.DurationSeconds, longest.StartedAt),
            CurrentStreak = CurrentStreak(playDays, today),
            LongestStreak = LongestStreak(playDays, period.From, lastCounted),
            TrendUnit = unit,
            TrendGames = trendGames,
            Trend = Buckets(period, unit, firstDayOfWeek, perGameDay, trendGames.Select(g => g.GameId).ToList()),
            Ranking = ranking,
            FirstDayOfWeek = firstDayOfWeek,
            HourOfWeek = hourOfWeek.Select(v => (long)Math.Round(v)).ToArray(),
            ByStatus = ranking
                .GroupBy(g => byId[g.GameId].Status)
                .Select(g => new CategoryShare(g.Key.ToString(), g.Sum(x => x.Seconds)))
                .OrderByDescending(c => c.Seconds)
                .ToList(),
            ByTag = ranking
                .SelectMany(g => byId[g.GameId].Tags.Distinct(StringComparer.OrdinalIgnoreCase).Select(tag => (Tag: tag, g.Seconds)))
                .GroupBy(x => x.Tag, StringComparer.OrdinalIgnoreCase)
                .Select(g => new CategoryShare(g.First().Tag, g.Sum(x => x.Seconds)))
                .OrderByDescending(c => c.Seconds)
                .ThenBy(c => c.Key, StringComparer.CurrentCultureIgnoreCase)
                .Take(TagCount)
                .ToList(),
            Calendar = calendar,
            CalendarPeriod = new StatsPeriod(calendarFrom, calendarTo),
        };
    }

    public static GamePlaytimeReport BuildForGame(Game game, IReadOnlyList<PlaySession> sessions, PlaytimeMode steamMode, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(sessions);
        var byId = new Dictionary<Guid, Game> { [game.Id] = game };
        var valid = Counted(sessions.Where(s => s.GameId == game.Id), byId, steamMode).OrderBy(s => s.StartedAt).ToList();
        var unknown = UnknownSeconds([game], valid, steamMode).GetValueOrDefault(game.Id);

        var days = new SortedDictionary<DateOnly, double>();
        foreach (var session in valid)
        {
            foreach (var (local, seconds) in Split(session, zone))
            {
                var day = DateOnly.FromDateTime(local);
                days[day] = days.GetValueOrDefault(day) + seconds;
            }
        }

        var cumulative = new List<(DateOnly, long)>();
        var running = (double)unknown;
        foreach (var (day, seconds) in days)
        {
            running += seconds;
            cumulative.Add((day, (long)Math.Round(running)));
        }

        var dated = valid.Sum(s => s.DurationSeconds);
        return new GamePlaytimeReport
        {
            TotalSeconds = dated + unknown,
            UnknownSeconds = unknown,
            SessionCount = valid.Count,
            FirstPlayed = valid.FirstOrDefault()?.StartedAt,
            LastPlayed = valid.Count == 0 ? null : valid.Max(s => s.EndedAt ?? s.LastHeartbeatAt),
            AverageSessionSeconds = valid.Count == 0 ? 0 : dated / valid.Count,
            LongestSessionSeconds = valid.Count == 0 ? 0 : valid.Max(s => s.DurationSeconds),
            PlayDays = days.Count(kv => kv.Value >= MinimumPlayDaySeconds),
            Cumulative = cumulative,
        };
    }

    /// <summary>Finished sessions of known games, without estimated Steam sessions for games counted by Vintner.</summary>
    private static IEnumerable<PlaySession> Counted(IEnumerable<PlaySession> sessions, Dictionary<Guid, Game> games, PlaytimeMode steamMode) =>
        sessions.Where(s => s.State != SessionState.Running
                            && s.DurationSeconds > 0
                            && games.TryGetValue(s.GameId, out var game)
                            && (s.Source != SessionSource.SteamDelta || SteamPlaytimeRules.EffectiveMode(game, steamMode) != PlaytimeMode.Vintner));

    /// <summary>Steam's total minus the dated sessions, for games counted by Steam's total.</summary>
    private static Dictionary<Guid, long> UnknownSeconds(IEnumerable<Game> games, IReadOnlyList<PlaySession> counted, PlaytimeMode steamMode)
    {
        var result = new Dictionary<Guid, long>();
        foreach (var game in games)
        {
            var summary = SteamPlaytimeRules.Summarize(game, steamMode);
            if (summary.Mode == PlaytimeMode.Vintner || summary.SteamSeconds is not { } steam)
            {
                continue;
            }

            var dated = counted.Where(s => s.GameId == game.Id).Sum(s => s.DurationSeconds);
            if (steam > dated)
            {
                result[game.Id] = steam - dated;
            }
        }

        return result;
    }

    /// <summary>Splits a session at local hour boundaries, scaling wall time to the played duration.</summary>
    internal static IEnumerable<(DateTime Local, double Seconds)> Split(PlaySession session, TimeZoneInfo zone)
    {
        var start = session.StartedAt;
        var end = session.EndedAt ?? session.LastHeartbeatAt;
        if (end <= start)
        {
            yield return (TimeZoneInfo.ConvertTime(start, zone).DateTime, session.DurationSeconds);
            yield break;
        }

        var scale = session.DurationSeconds / (end - start).TotalSeconds;
        var t = start;
        while (t < end)
        {
            var local = TimeZoneInfo.ConvertTime(t, zone);
            var next = t + TimeSpan.FromTicks(TimeSpan.TicksPerHour - (local.TimeOfDay.Ticks % TimeSpan.TicksPerHour));
            if (next > end)
            {
                next = end;
            }

            yield return (local.DateTime, (next - t).TotalSeconds * scale);
            t = next;
        }
    }

    private static DateOnly LocalDay(DateTimeOffset time, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, zone).DateTime);

    internal static TrendUnit UnitFor(StatsPeriod period) => period.Days switch
    {
        <= 31 => TrendUnit.Day,
        <= 120 => TrendUnit.Week,
        <= 1100 => TrendUnit.Month,
        _ => TrendUnit.Year,
    };

    private static List<TrendBucket> Buckets(
        StatsPeriod period, TrendUnit unit, DayOfWeek firstDayOfWeek, Dictionary<(Guid Game, DateOnly Day), double> perGameDay, List<Guid> series)
    {
        var buckets = new List<TrendBucket>();
        var start = unit switch
        {
            TrendUnit.Week => StatsPeriod.StartOfWeek(period.From, firstDayOfWeek),
            TrendUnit.Month => new DateOnly(period.From.Year, period.From.Month, 1),
            TrendUnit.Year => new DateOnly(period.From.Year, 1, 1),
            _ => period.From,
        };
        var byDay = perGameDay.GroupBy(kv => kv.Key.Day).ToDictionary(g => g.Key, g => g.ToList());
        while (start <= period.To)
        {
            var next = unit switch
            {
                TrendUnit.Week => start.AddDays(7),
                TrendUnit.Month => start.AddMonths(1),
                TrendUnit.Year => start.AddYears(1),
                _ => start.AddDays(1),
            };
            var sums = new double[series.Count + 1];
            for (var day = start; day < next; day = day.AddDays(1))
            {
                if (!byDay.TryGetValue(day, out var entries))
                {
                    continue;
                }

                foreach (var (key, seconds) in entries)
                {
                    var index = series.IndexOf(key.Game);
                    sums[index < 0 ? series.Count : index] += seconds;
                }
            }

            var segments = series.Select((id, i) => new TrendSegment(id, (long)Math.Round(sums[i]))).ToList();
            segments.Add(new TrendSegment(null, (long)Math.Round(sums[series.Count])));
            buckets.Add(new TrendBucket(start, next.AddDays(-1), segments));
            start = next;
        }

        return buckets;
    }

    private static int CurrentStreak(HashSet<DateOnly> played, DateOnly today)
    {
        var day = played.Contains(today) ? today : today.AddDays(-1);
        var streak = 0;
        while (played.Contains(day))
        {
            streak++;
            day = day.AddDays(-1);
        }

        return streak;
    }

    private static int LongestStreak(HashSet<DateOnly> played, DateOnly from, DateOnly to)
    {
        int best = 0, current = 0;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            current = played.Contains(day) ? current + 1 : 0;
            best = Math.Max(best, current);
        }

        return best;
    }
}
