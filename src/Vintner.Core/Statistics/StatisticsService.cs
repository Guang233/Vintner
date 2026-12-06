using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Settings;

namespace Vintner.Core.Statistics;

/// <summary>Loads games and sessions and builds dashboard reports in the local time zone.</summary>
public sealed class StatisticsService(IGameRepository games, IPlaySessionRepository sessions, ISettingsService settings, TimeProvider time)
{
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).DateTime);

    /// <param name="firstDayOfWeek">Usually the UI culture's first day of the week.</param>
    public async Task<PlaytimeReport> GetReportAsync(StatsRange range, DayOfWeek firstDayOfWeek, CancellationToken cancellationToken = default)
    {
        var allGames = await games.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var finished = await sessions.GetFinishedAsync(cancellationToken).ConfigureAwait(false);
        var zone = time.LocalTimeZone;
        var firstDay = firstDayOfWeek;
        var today = Today;
        DateOnly? firstPlayed = finished.Count == 0
            ? null
            : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(finished.Min(s => s.StartedAt), zone).DateTime);
        var period = StatsPeriod.For(range, today, firstDay, firstPlayed);
        return PlaytimeCalculator.Build(allGames, finished, period, range == StatsRange.All, settings.Current.Steam.PlaytimeMode, zone, firstDay, today);
    }

    public async Task<GamePlaytimeReport> GetGameReportAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var all = await sessions.GetForGameAsync(game.Id, cancellationToken).ConfigureAwait(false);
        return PlaytimeCalculator.BuildForGame(game, all, settings.Current.Steam.PlaytimeMode, time.LocalTimeZone);
    }
}
