using System.Globalization;
using Vintner.Core.Localization;

namespace Vintner.Localization;

/// <summary>Localized formatting of durations and dates (docs/modules/09-i18n.md §3).</summary>
public static class Format
{
    public static string Duration(TimeSpan duration)
    {
        var minutes = (long)duration.TotalMinutes;
        if (minutes < 1)
        {
            return Localizer.Instance["Duration.LessThanMinute"];
        }

        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0)
        {
            return Text("Duration.Minutes", ("m", rest));
        }

        return rest == 0 ? Text("Duration.Hours", ("h", hours)) : Text("Duration.HoursMinutes", ("h", hours), ("m", rest));
    }

    public static string Duration(long seconds) => Duration(TimeSpan.FromSeconds(seconds));

    /// <summary>File size in KB/MB/GB.</summary>
    public static string Size(long bytes) => bytes >= 1L << 30
        ? string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0:0.0} GB", bytes / (double)(1L << 30))
        : bytes is > 0 and < 1L << 20
        ? string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0:0} KB", Math.Ceiling(bytes / 1024d))
        : string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0:0.#} MB", bytes / (double)(1L << 20));

    /// <summary>Clock style for running sessions: 1:02:03.</summary>
    public static string Clock(TimeSpan duration) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}");

    /// <summary>"today", "yesterday", "3 days ago", or a short date.</summary>
    public static string RelativeDate(DateTimeOffset value, DateTimeOffset? now = null)
    {
        var local = value.ToLocalTime().Date;
        var today = (now ?? DateTimeOffset.Now).ToLocalTime().Date;
        var days = (today - local).Days;
        return days switch
        {
            0 => Localizer.Instance["Date.Today"],
            1 => Localizer.Instance["Date.Yesterday"],
            > 1 and < 7 => Text("Date.DaysAgo", ("n", days)),
            _ => value.ToLocalTime().ToString("d", Localizer.Instance.Culture),
        };
    }

    /// <summary>With seconds, where two entries can fall into the same minute.</summary>
    public static string DateTimeSeconds(DateTimeOffset value) =>
        value.ToLocalTime().ToString("G", Localizer.Instance.Culture);

    public static string DateTime(DateTimeOffset value) =>
        value.ToLocalTime().ToString("g", Localizer.Instance.Culture);

    public static string Text(string key, params (string Name, object? Value)[] arguments) =>
        Localizer.Instance.Format(LocalizableText.Of(key, arguments));

    /// <summary>"text (detail)" with the language's parentheses; just the text without a detail.</summary>
    public static string Parenthetical(string text, string? detail) =>
        string.IsNullOrEmpty(detail) ? text : Text("Common.Parenthetical", ("text", text), ("detail", detail));

    /// <summary>Joins items with the language's list separator (", " or "、"), skipping empty ones.</summary>
    public static string List(IEnumerable<string?> items) =>
        string.Join(Localizer.Instance["Common.ListSeparator"], items.Where(s => !string.IsNullOrEmpty(s)));
}
