using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Vintner.Controls.Charts;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Statistics;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Library;

namespace Vintner.ViewModels.Pages;

/// <summary>A series in a chart legend: a swatch and a name.</summary>
public sealed record LegendItem(string Name, IBrush Swatch);

/// <summary>A row of a ranked list (games or tags).</summary>
/// <param name="Game">The game, for its cover (games only).</param>
public sealed record RankRow(int Rank, string Name, string Value, string? Detail, double Fraction, Guid? GameId, GameItemViewModel? Game = null)
{
    public bool HasDetail => Detail is not null;
}

/// <summary>A row of the trend table view (the chart's accessible alternative).</summary>
public sealed record TrendRow(string Period, string Total, string Breakdown);

/// <summary>The play time dashboard (docs/modules/08-playtime.md §4).</summary>
public sealed partial class StatsPageViewModel : PageViewModel
{
    private const int RankingSize = 10;

    private readonly StatisticsService _statistics;
    private readonly GameActions _actions;
    private readonly LibraryService _library;
    private int _version;

    public StatsPageViewModel(StatisticsService statistics, GameActions actions, LibraryService library, GameSessionService sessions)
        : base("Nav.Stats", MaterialIconKind.ChartBar)
    {
        _statistics = statistics;
        _actions = actions;
        _library = library;

        // Stale while hidden; reloaded when shown or when something changes on screen.
        library.Changed += (_, _) => Dispatcher.UIThread.Post(ReloadIfShown);
        sessions.SessionEnded += (_, _) => Dispatcher.UIThread.Post(ReloadIfShown);
        Localizer.Instance.CultureChanged += (_, _) => ReloadIfShown();
        AxisFormatter = AxisText;
        ValueFormatter = seconds => seconds <= 0 ? Localizer.Instance["Stats.NoPlay"] : Format.Duration((long)seconds);
    }

    public Func<double, string> AxisFormatter { get; }

    public Func<double, string> ValueFormatter { get; }

    /// <summary>Index into <see cref="StatsRange"/>; month by default.</summary>
    [ObservableProperty]
    public partial int Range { get; set; } = (int)StatsRange.Month;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowContent))]
    public partial bool IsLoaded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowContent))]
    public partial PlaytimeReport? Report { get; set; }

    /// <summary>Hidden pages are not reloaded on every change; they reload when shown.</summary>
    private bool IsShown { get; set; }

    public bool ShowEmpty => IsLoaded && Report is { IsEmpty: true };

    public bool ShowContent => Report is { IsEmpty: false };

    public string PeriodText { get; private set; } = string.Empty;

    // ---- Overview ----
    public string TotalText { get; private set; } = string.Empty;

    public string? UnknownText { get; private set; }

    // Each tile: a figure, then one line of context.
    public string AverageText { get; private set; } = string.Empty;

    public string PlayDaysText { get; private set; } = string.Empty;

    public string StreakText { get; private set; } = string.Empty;

    public string SessionsText { get; private set; } = string.Empty;

    public string GamesText { get; private set; } = string.Empty;

    public string LongestSessionText { get; private set; } = string.Empty;

    public string? LongestSessionDetail { get; private set; }

    // ---- Trend ----
    public IReadOnlyList<ChartColumn> TrendColumns { get; private set; } = [];

    public IReadOnlyList<ChartSeries> TrendSeries { get; private set; } = [];

    public IReadOnlyList<LegendItem> TrendLegend { get; private set; } = [];

    public IReadOnlyList<TrendRow> TrendRows { get; private set; } = [];

    [ObservableProperty]
    public partial bool ShowTrendTable { get; set; }

    // ---- Calendar and weekday × hour ----
    public IReadOnlyList<HeatCell> CalendarCells { get; private set; } = [];

    public IReadOnlyList<string?> CalendarRowLabels { get; private set; } = [];

    public IReadOnlyDictionary<int, string> CalendarColumnLabels { get; private set; } = new Dictionary<int, string>();

    public string CalendarSummary { get; private set; } = string.Empty;

    public bool HasCalendar => CalendarCells.Any(c => c.Value > 0);

    public IReadOnlyList<HeatCell> HourCells { get; private set; } = [];

    public IReadOnlyList<string?> HourRowLabels { get; private set; } = [];

    public IReadOnlyDictionary<int, string> HourColumnLabels { get; private set; } = new Dictionary<int, string>();

    /// <summary>The hour most play starts in, e.g. "Mostly around 8:00 PM".</summary>
    public string? PeakHourText { get; private set; }

    // ---- Rankings and shares ----
    public IReadOnlyList<RankRow> Ranking { get; private set; } = [];

    public IReadOnlyList<ChartPart> StatusParts { get; private set; } = [];

    public IReadOnlyList<LegendItem> StatusLegend { get; private set; } = [];

    public IReadOnlyList<RankRow> Tags { get; private set; } = [];

    public bool HasTags => Tags.Count > 0;

    public override void OnActivated()
    {
        IsShown = true;
        LoadAsync().Forget();
    }

    public override void OnDeactivated() => IsShown = false;

    partial void OnRangeChanged(int value) => LoadAsync().Forget();

    [RelayCommand]
    private void OpenGame(RankRow row)
    {
        if (row.GameId is { } id)
        {
            _actions.ShowDetails(id);
        }
    }

    [RelayCommand]
    private void ToggleTrendTable() => ShowTrendTable = !ShowTrendTable;

    private void ReloadIfShown()
    {
        if (IsShown && IsLoaded)
        {
            LoadAsync().Forget();
        }
    }

    public async Task LoadAsync()
    {
        var version = ++_version;
        var culture = Localizer.Instance.Culture;
        var report = await _statistics.GetReportAsync((StatsRange)Range, culture.DateTimeFormat.FirstDayOfWeek);
        var games = (await _library.GetAllAsync()).ToDictionary(g => g.Id);
        if (version != _version)
        {
            return;
        }

        Apply(report, culture, games);
        Report = report;
        IsLoaded = true;
    }

    private void Apply(PlaytimeReport report, CultureInfo culture, Dictionary<Guid, Game> games)
    {
        var today = _statistics.Today;
        PeriodText = report.Period.From == report.Period.To
            ? report.Period.From.ToString("D", culture)
            : Format.Text("Common.DateRange", ("from", report.Period.From.ToString("d", culture)), ("to", (report.Period.To > today ? today : report.Period.To).ToString("d", culture)));

        TotalText = Format.Duration(report.TotalSeconds);
        UnknownText = report.UnknownSeconds > 0 ? Format.Text("Stats.Unknown", ("time", Format.Duration(report.UnknownSeconds))) : null;
        AverageText = Format.Text("Stats.Tile.Average", ("time", Format.Duration(report.AverageSecondsPerDay)));
        PlayDaysText = Format.Text("Stats.Tile.Days", ("n", report.PlayDays.ToString("N0", culture)));
        StreakText = Format.Text("Stats.Tile.Streak", ("current", report.CurrentStreak.ToString("N0", culture)), ("longest", report.LongestStreak.ToString("N0", culture)));
        SessionsText = Format.Text("Stats.Tile.Sessions", ("n", report.SessionCount.ToString("N0", culture)));
        GamesText = Format.Text("Stats.Tile.Games", ("n", report.GamesPlayed.ToString("N0", culture)));
        LongestSessionText = report.LongestSession is { } longest ? Format.Duration(longest.Seconds) : "—";
        LongestSessionDetail = report.LongestSession is { } session
            ? Format.Text("Stats.Tile.Longest", ("game", session.Title), ("date", session.StartedAt.LocalDateTime.ToString("M", culture)))
            : null;

        BuildTrend(report, culture);
        BuildCalendar(report, culture);
        BuildHours(report, culture);

        var top = report.Ranking.Count == 0 ? 1 : report.Ranking[0].Seconds;
        Ranking = report.Ranking.Take(RankingSize)
            .Select((g, i) => new RankRow(i + 1, g.Title, Format.Duration(g.Seconds), g.Sessions > 0 ? Format.Text("Stats.SessionsCount", ("n", g.Sessions)) : null, (double)g.Seconds / top, g.GameId,
                games.TryGetValue(g.GameId, out var game) ? new GameItemViewModel(game, _actions, null) : null))
            .ToList();

        var dark = Avalonia.Application.Current?.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var statuses = report.ByStatus.Where(s => s.Seconds > 0).ToList();
        StatusParts = statuses.Select(s => new ChartPart(Localizer.Instance["Game.Status." + s.Key], s.Seconds, SlotOf(s.Key))).ToList();
        StatusLegend = statuses.Select(s => new LegendItem(Localizer.Instance["Game.Status." + s.Key], new SolidColorBrush(ChartPalette.Categorical(SlotOf(s.Key), dark)))).ToList();

        var topTag = report.ByTag.Count == 0 ? 1 : report.ByTag[0].Seconds;
        Tags = report.ByTag.Select((t, i) => new RankRow(i + 1, t.Key, Format.Duration(t.Seconds), null, (double)t.Seconds / topTag, null)).ToList();

        OnPropertyChanged(string.Empty);
    }

    /// <summary>Statuses keep their color whatever the period shows (color follows the entity).</summary>
    private static int SlotOf(string status) => Enum.TryParse<PlayStatus>(status, out var s) ? (int)s : 0;

    private void BuildTrend(PlaytimeReport report, CultureInfo culture)
    {
        var dark = Avalonia.Application.Current?.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var other = report.Trend.Any(b => b.Segments[^1].Seconds > 0);
        var series = report.TrendGames.Select((g, i) => new ChartSeries(g.Title, i)).ToList();
        series.Add(new ChartSeries(Localizer.Instance["Stats.Other"], series.Count, IsOther: true));
        TrendSeries = series;
        TrendLegend = series
            .Where(s => !s.IsOther || other)
            .Select(s => new LegendItem(s.Name, new SolidColorBrush(s.IsOther ? ChartPalette.Other(dark) : ChartPalette.Categorical(s.Slot, dark))))
            .ToList();
        TrendColumns = report.Trend
            .Select(b => new ChartColumn(AxisLabel(b, report.TrendUnit, report.Period, culture), BucketTitle(b, report.TrendUnit, culture), b.Segments.Select(s => (double)s.Seconds).ToList()))
            .ToList();
        TrendRows = report.Trend
            .Where(b => b.TotalSeconds > 0)
            .Select(b => new TrendRow(
                BucketTitle(b, report.TrendUnit, culture),
                Format.Duration(b.TotalSeconds),
                Format.List(b.Segments.Select((s, i) => (s, i)).Where(x => x.s.Seconds > 0).Select(x => $"{series[x.i].Name} {Format.Duration(x.s.Seconds)}"))))
            .ToList();
    }

    private static string AxisLabel(TrendBucket bucket, TrendUnit unit, StatsPeriod period, CultureInfo culture) => unit switch
    {
        TrendUnit.Day when period.Days <= 7 => culture.DateTimeFormat.GetAbbreviatedDayName(bucket.Start.DayOfWeek),
        TrendUnit.Day => bucket.Start.Day.ToString(culture),
        TrendUnit.Week => bucket.Start.ToString("M/d", culture),
        TrendUnit.Month => culture.DateTimeFormat.GetAbbreviatedMonthName(bucket.Start.Month),
        _ => bucket.Start.Year.ToString(culture),
    };

    private static string BucketTitle(TrendBucket bucket, TrendUnit unit, CultureInfo culture) => unit switch
    {
        TrendUnit.Day => bucket.Start.ToString("D", culture),
        TrendUnit.Week => Format.Text("Common.DateRange", ("from", bucket.Start.ToString("d", culture)), ("to", bucket.End.ToString("d", culture))),
        TrendUnit.Month => bucket.Start.ToString("Y", culture),
        _ => bucket.Start.Year.ToString(culture),
    };

    private void BuildCalendar(PlaytimeReport report, CultureInfo culture)
    {
        var from = report.CalendarPeriod.From;
        var to = report.CalendarPeriod.To;
        var cells = new List<HeatCell>();
        var months = new Dictionary<int, string>();
        var lastMonth = -1;
        for (var day = from; day < StartOfWeekAfter(to, report.FirstDayOfWeek); day = day.AddDays(1))
        {
            var index = day.DayNumber - from.DayNumber;
            if (index % 7 == 0 && day.Month != lastMonth && day.Day <= 7)
            {
                // A label at the first column of each month, unless it would crowd the previous one.
                if (months.Keys.All(k => (index / 7) - k >= 3))
                {
                    months[index / 7] = culture.DateTimeFormat.GetAbbreviatedMonthName(day.Month);
                }

                lastMonth = day.Month;
            }

            var seconds = report.Calendar.GetValueOrDefault(day);
            cells.Add(day > to
                ? new HeatCell(null, string.Empty)
                : new HeatCell(seconds, day.ToString("D", culture)));
        }

        CalendarCells = cells;
        CalendarColumnLabels = months;
        CalendarRowLabels = WeekdayLabels(report.FirstDayOfWeek, culture, sparse: true);
        var total = report.Calendar.Values.Sum();
        CalendarSummary = Format.Text("Stats.Calendar.Summary", ("time", Format.Duration(total)), ("days", report.Calendar.Count(kv => kv.Value >= 60)));
    }

    private static DateOnly StartOfWeekAfter(DateOnly day, DayOfWeek firstDay) => StatsPeriod.StartOfWeek(day, firstDay).AddDays(7);

    private void BuildHours(PlaytimeReport report, CultureInfo culture)
    {
        var rowNames = WeekdayLabels(report.FirstDayOfWeek, culture, sparse: false);
        var cells = new List<HeatCell>();
        for (var hour = 0; hour < 24; hour++)
        {
            for (var row = 0; row < 7; row++)
            {
                var day = (DayOfWeek)(((int)report.FirstDayOfWeek + row) % 7);
                cells.Add(new HeatCell(report.HourOfWeek[(row * 24) + hour], $"{culture.DateTimeFormat.GetDayName(day)} {hour:00}:00–{(hour + 1) % 24:00}:00"));
            }
        }

        HourCells = cells;
        HourRowLabels = rowNames;
        HourColumnLabels = new Dictionary<int, string> { [0] = "0", [6] = "6", [12] = "12", [18] = "18" };

        var byHour = Enumerable.Range(0, 24).Select(h => Enumerable.Range(0, 7).Sum(row => report.HourOfWeek[(row * 24) + h])).ToList();
        var peak = byHour.IndexOf(byHour.Max());
        PeakHourText = byHour[peak] > 0
            ? Format.Text("Stats.Hours.Peak", ("time", DateTime.Today.AddHours(peak).ToString("t", culture)))
            : null;
    }

    private static List<string?> WeekdayLabels(DayOfWeek first, CultureInfo culture, bool sparse) =>
        Enumerable.Range(0, 7)
            .Select(i => sparse && i % 2 == 0 ? null : culture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(((int)first + i) % 7)))
            .ToList();

    /// <summary>Axis ticks: whole hours, or minutes below an hour.</summary>
    private static string AxisText(double seconds)
    {
        if (seconds <= 0)
        {
            return "0";
        }

        var hours = seconds / 3600;
        return hours >= 1
            ? Format.Text("Stats.Axis.Hours", ("h", hours.ToString("0.#", Localizer.Instance.Culture)))
            : Format.Text("Stats.Axis.Minutes", ("m", Math.Round(seconds / 60)));
    }
}
