using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SukiUI.Dialogs;
using Vintner.Core.Platform;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Dialogs;

public enum LogLevelFilter
{
    All,
    Warnings,
    Errors,
}

/// <summary>One log event: the header line and its continuation (exception) lines.</summary>
public sealed record LogEntry(string Level, string Text);

/// <summary>
/// The application log (docs/02-architecture.md §6.2, §6.6): recent entries of a day, filtered by
/// level and text, with copy, open folder and diagnostics export for bug reports.
/// </summary>
public sealed partial class LogViewerDialogViewModel : ViewModelBase
{
    /// <summary>Only the end of large logs is shown.</summary>
    public const int MaxEntries = 2000;

    private readonly ISukiDialog _dialog;
    private readonly IAppPaths _paths;
    private readonly UiShell _shell;
    private List<LogEntry> _entries = [];

    public LogViewerDialogViewModel(ISukiDialog dialog, IAppPaths paths, UiShell shell)
    {
        _dialog = dialog;
        _paths = paths;
        _shell = shell;
        Levels = Enum.GetValues<LogLevelFilter>().Select(l => OptionItem.Localized(l, $"Log.Level.{l}")).ToList();
        SelectedLevel = Levels[0];
        Files = Directory.Exists(paths.LogsDirectory)
            ? new DirectoryInfo(paths.LogsDirectory).EnumerateFiles("vintner-*.log")
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Select(f => OptionItem.Fixed(f.FullName, DayOf(f.Name)))
                .ToList()
            : [];
        SelectedFile = Files.Count > 0 ? Files[0] : null;
    }

    public IReadOnlyList<OptionItem> Files { get; }

    public bool HasFiles => Files.Count > 0;

    [ObservableProperty]
    public partial OptionItem? SelectedFile { get; set; }

    public IReadOnlyList<OptionItem> Levels { get; }

    [ObservableProperty]
    public partial OptionItem SelectedLevel { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>The filtered log, newest last.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsExporting { get; set; }

    partial void OnSelectedFileChanged(OptionItem? value) => Load();

    partial void OnSelectedLevelChanged(OptionItem value) => Apply();

    partial void OnSearchTextChanged(string value) => Apply();

    [RelayCommand]
    private void Refresh() => Load();

    [RelayCommand]
    private Task Copy() => UiShell.CopyAsync(Text);

    [RelayCommand]
    private void OpenFolder() => UiShell.OpenFolder(_paths.LogsDirectory);

    [RelayCommand]
    private async Task ExportDiagnostics()
    {
        IsExporting = true;
        try
        {
            await _shell.ExportDiagnosticsAsync();
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    private void Close() => _dialog.Dismiss();

    private void Load()
    {
        _entries = SelectedFile?.Value is string path ? Read(path) : [];
        Apply();
    }

    private void Apply()
    {
        var level = (LogLevelFilter)SelectedLevel.Value;
        var query = SearchText.Trim();
        var shown = _entries
            .Where(e => level switch
            {
                LogLevelFilter.Errors => e.Level is "ERR" or "FTL",
                LogLevelFilter.Warnings => e.Level is "WRN" or "ERR" or "FTL",
                _ => true,
            })
            .Where(e => query.Length == 0 || e.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Text = string.Join(Environment.NewLine, shown.Select(e => e.Text));
        SummaryText = Format.Text("Log.Summary", ("shown", shown.Count), ("total", _entries.Count));
    }

    /// <summary>Reads the last <see cref="MaxEntries"/> entries; the current log is still being written.</summary>
    public static List<LogEntry> Read(string path)
    {
        string text;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        catch (IOException)
        {
            return [];
        }

        return Parse(text).TakeLast(MaxEntries).ToList();
    }

    /// <summary>Groups lines into entries: a new entry starts with a timestamp and a level.</summary>
    public static IEnumerable<LogEntry> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string? level = null;
        var current = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            var match = EntryStart().Match(line);
            if (match.Success)
            {
                if (level is not null)
                {
                    yield return new LogEntry(level, current.ToString().TrimEnd());
                }

                level = match.Groups[1].Value;
                current.Clear();
            }
            else if (level is null)
            {
                continue;
            }

            current.Append(line.TrimEnd('\r')).Append('\n');
        }

        if (level is not null)
        {
            yield return new LogEntry(level, current.ToString().TrimEnd());
        }
    }

    private static string DayOf(string fileName) =>
        fileName.Length >= "vintner-yyyyMMdd".Length && DateOnly.TryParseExact(fileName["vintner-".Length..("vintner-".Length + 8)], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day.ToString("D", Localizer.Instance.Culture)
            : fileName;

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[([A-Z]{3})\]")]
    private static partial Regex EntryStart();
}
