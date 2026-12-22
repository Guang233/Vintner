using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Games;
using Vintner.Localization;
using Vintner.Services;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>Adds a play session by hand or corrects a recorded one (FR-PT-03).</summary>
public sealed partial class SessionDialogViewModel : ViewModelBase
{
    private const int MaxHours = 9999;

    private readonly IDialog _dialog;
    private readonly Guid _gameId;
    private readonly PlaySession? _session;
    private readonly DateTimeOffset _now;
    private readonly Func<PlaySession, Task> _save;
    private readonly (string Date, string Time, string Hours, string Minutes) _initial;

    public SessionDialogViewModel(IDialog dialog, Guid gameId, PlaySession? session, DateTimeOffset now, Func<PlaySession, Task> save)
    {
        _dialog = dialog;
        _gameId = gameId;
        _session = session;
        _now = now;
        _save = save;
        var start = (session?.StartedAt ?? now.AddHours(-1)).ToLocalTime();
        var minutes = session is null ? 60 : (long)Math.Round(session.DurationSeconds / 60d);
        Date = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Time = start.ToString("HH:mm", CultureInfo.InvariantCulture);
        Hours = (minutes / 60).ToString(CultureInfo.InvariantCulture);
        Minutes = (minutes % 60).ToString(CultureInfo.InvariantCulture);
        _initial = (Date, Time, Hours, Minutes);
    }

    public string Heading => Localizer.Instance[_session is null ? "Session.Add" : "Session.Edit"];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))]
    public partial string Date { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))]
    public partial string Time { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))]
    public partial string Hours { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))]
    public partial string Minutes { get; set; }

    public string? Problem => Parse().Problem is { } key ? Localizer.Instance[key] : null;

    public bool HasProblem => Problem is not null;

    private bool CanSave() => Parse().Problem is null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        var (start, duration, problem) = Parse();
        if (problem is not null)
        {
            return;
        }

        _dialog.Dismiss();
        if (_session is not null && _initial == (Date, Time, Hours, Minutes))
        {
            return; // nothing changed; the fields are coarser than what was recorded
        }

        // The start keeps its seconds unless it was changed.
        if (_session is not null && (_initial.Date, _initial.Time) == (Date, Time))
        {
            start = _session.StartedAt;
        }

        var end = start + duration;
        await _save(new PlaySession
        {
            Id = _session?.Id ?? Guid.NewGuid(),
            GameId = _gameId,
            LaunchProfileId = _session?.LaunchProfileId,
            StartedAt = start,
            EndedAt = end,
            LastHeartbeatAt = end,
            DurationSeconds = (long)duration.TotalSeconds,
            Source = _session?.Source ?? SessionSource.Manual,
            State = SessionState.Completed,
            ExitCode = _session?.ExitCode,
            TrackingMethod = _session?.TrackingMethod,
        });
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();

    private (DateTimeOffset Start, TimeSpan Duration, string? Problem) Parse()
    {
        if (!DateOnly.TryParseExact(Date.Trim(), ["yyyy-M-d", "yyyy/M/d", "yyyy.M.d"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return (default, default, "Session.Error.Date");
        }

        if (!TimeOnly.TryParseExact(Time.Trim().Replace('：', ':'), ["H:m", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return (default, default, "Session.Error.Time");
        }

        if (!TryCount(Hours, MaxHours, out var hours) || !TryCount(Minutes, 59, out var minutes) || hours + minutes == 0)
        {
            return (default, default, "Session.Error.Duration");
        }

        var start = new DateTimeOffset(date.ToDateTime(time, DateTimeKind.Local)).ToUniversalTime();
        var duration = new TimeSpan(hours, minutes, 0);
        return (start, duration, start + duration > _now.AddMinutes(1) ? "Session.Error.Future" : null);
    }

    /// <summary>An empty field counts as zero.</summary>
    private static bool TryCount(string text, int max, out int value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(text)
               || (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= max);
    }
}
