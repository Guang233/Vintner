using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SukiUI.Dialogs;
using Vintner.Core.Diagnostics;
using Vintner.Core.Platform;
using Vintner.Localization;
using Vintner.Logging;
using Vintner.Services;

namespace Vintner.ViewModels.Dialogs;

/// <summary>
/// The application log and crash reports (docs/02-architecture.md §6.2, §6.6), filtered like logcat:
/// minimum priority, tag and text. Today's log follows new entries live.
/// </summary>
public sealed partial class LogViewerDialogViewModel : ViewModelBase
{
    /// <summary>Only the end of large logs is shown.</summary>
    public const int MaxEntries = 5000;

    private const string AllTags = "*";

    private readonly ISukiDialog _dialog;
    private readonly IAppPaths _paths;
    private readonly UiShell _shell;
    private readonly LogHub? _hub;
    private List<LogLine> _entries = [];
    private bool _loading;

    public LogViewerDialogViewModel(ISukiDialog dialog, IAppPaths paths, UiShell shell, LogHub? hub = null, string? file = null)
    {
        _dialog = dialog;
        _paths = paths;
        _shell = shell;
        _hub = hub;
        Levels =
        [
            OptionItem.Localized(LogPriority.Verbose, "Log.Level.All"),
            OptionItem.Localized(LogPriority.Debug, "Log.Level.Debug"),
            OptionItem.Localized(LogPriority.Info, "Log.Level.Info"),
            OptionItem.Localized(LogPriority.Warn, "Log.Level.Warnings"),
            OptionItem.Localized(LogPriority.Error, "Log.Level.Errors"),
        ];
        SelectedLevel = Levels[0];
        Files = ListFiles(paths, hub);
        SelectedFile = Files.FirstOrDefault(f => file is not null && string.Equals((string)f.Value, file, StringComparison.Ordinal))
                       ?? (Files.Count > 0 ? Files[0] : null);
        if (_hub is not null)
        {
            _hub.Written += OnWritten;
        }
    }

    public IReadOnlyList<OptionItem> Files { get; }

    public bool HasFiles => Files.Count > 0;

    [ObservableProperty]
    public partial OptionItem? SelectedFile { get; set; }

    public IReadOnlyList<OptionItem> Levels { get; }

    [ObservableProperty]
    public partial OptionItem SelectedLevel { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<OptionItem> Tags { get; set; } = [];

    [ObservableProperty]
    public partial OptionItem? SelectedTag { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>The filtered entries, oldest first.</summary>
    [ObservableProperty]
    public partial ObservableCollection<LogLine> Entries { get; set; } = [];

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    /// <summary>Today's log is shown: new entries are appended as they are written.</summary>
    [ObservableProperty]
    public partial bool IsLive { get; set; }

    [ObservableProperty]
    public partial bool IsExporting { get; set; }

    /// <summary>The filtered entries as text.</summary>
    public string Text => string.Join('\n', Entries.Select(e => e.Format()));

    partial void OnSelectedFileChanged(OptionItem? value) => Load();

    partial void OnSelectedLevelChanged(OptionItem value) => Apply();

    partial void OnSelectedTagChanged(OptionItem? value) => Apply();

    partial void OnSearchTextChanged(string value) => Apply();

    [RelayCommand]
    private void Refresh() => Load();

    [RelayCommand]
    private Task Copy() => UiShell.CopyAsync(Text);

    [RelayCommand]
    private void OpenFolder() => UiShell.OpenFolder(SelectedFile?.Value is string path && Path.GetDirectoryName(path) is { } directory ? directory : _paths.LogsDirectory);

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
    private void Close()
    {
        Detach();
        _dialog.Dismiss();
    }

    public void Detach()
    {
        if (_hub is not null)
        {
            _hub.Written -= OnWritten;
        }
    }

    /// <summary>Today's log, earlier days, then crash reports, each newest first.</summary>
    private static List<OptionItem> ListFiles(IAppPaths paths, LogHub? hub)
    {
        var culture = Localizer.Instance.Culture;
        var today = hub?.CurrentFile;
        var files = new List<OptionItem>();
        if (Directory.Exists(paths.LogsDirectory))
        {
            files.AddRange(new DirectoryInfo(paths.LogsDirectory).EnumerateFiles("vintner-*.log")
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Select(f => OptionItem.Fixed(f.FullName, f.FullName == today ? Localizer.Instance["Log.Today"] : DayOf(f.Name, culture))));
        }

        if (today is not null && files.All(f => (string)f.Value != today))
        {
            files.Insert(0, OptionItem.Fixed(today, Localizer.Instance["Log.Today"]));
        }

        files.AddRange(CrashReports.List(paths).Select(f => OptionItem.Fixed(
            f.FullName,
            Format.Text("Log.CrashReport", ("time", f.LastWriteTime.ToString("g", culture))))));
        return files;
    }

    private void Load()
    {
        var path = SelectedFile?.Value as string;
        _entries = path is null ? [] : Read(path);
        IsLive = _hub is not null && path == _hub.CurrentFile;
        var selectedTag = SelectedTag?.Value as string;
        _loading = true;
        Tags = [OptionItem.Localized(AllTags, "Log.AllTags"), .. _entries.Select(e => e.Tag).Where(t => t.Length > 0)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).Select(t => OptionItem.Fixed(t, t))];
        SelectedTag = Tags.FirstOrDefault(t => (string)t.Value == selectedTag) ?? Tags[0];
        _loading = false;
        Apply();
    }

    private bool Matches(LogLine entry)
    {
        var level = (LogPriority)SelectedLevel.Value;
        var tag = SelectedTag?.Value as string ?? AllTags;
        var query = SearchText.Trim();
        return (entry.Time.Length == 0 || entry.Priority >= level)
               && (tag == AllTags || entry.Tag == tag)
               && (query.Length == 0
                   || entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || entry.Tag.Contains(query, StringComparison.OrdinalIgnoreCase)
                   || (entry.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    private void Apply()
    {
        if (_loading)
        {
            return;
        }

        Entries = new ObservableCollection<LogLine>(_entries.Where(Matches));
        UpdateSummary();
    }

    private void UpdateSummary() =>
        SummaryText = Format.Text("Log.Summary", ("shown", Entries.Count), ("total", _entries.Count));

    private void OnWritten(LogLine line) => Dispatcher.UIThread.Post(() =>
    {
        if (!IsLive)
        {
            return;
        }

        _entries.Add(line);
        if (line.Tag.Length > 0 && Tags.All(t => (string)t.Value != line.Tag))
        {
            var selected = SelectedTag;
            _loading = true;
            Tags = [.. Tags, OptionItem.Fixed(line.Tag, line.Tag)];
            SelectedTag = selected;
            _loading = false;
        }

        if (Matches(line))
        {
            Entries.Add(line);
        }

        UpdateSummary();
    });

    /// <summary>Reads the last <see cref="MaxEntries"/> entries; the current log is still being written.</summary>
    public static List<LogLine> Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return LogLine.Parse(reader.ReadToEnd()).TakeLast(MaxEntries).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string DayOf(string fileName, CultureInfo culture) =>
        fileName.Length >= "vintner-yyyyMMdd".Length && DateOnly.TryParseExact(fileName["vintner-".Length..("vintner-".Length + 8)], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day.ToString("D", culture)
            : fileName;
}

/// <summary>The exception behind an error: what the user saw, and the type, message and stack trace for a bug report.</summary>
public sealed partial class ErrorDetailsDialogViewModel(ISukiDialog dialog, Exception exception, UiShell shell) : ViewModelBase
{
    public string Message { get; } = UiShell.Describe(exception) ?? exception.Message;

    /// <summary><see cref="Exception.ToString"/>: type, message, inner exceptions and stack traces, credentials masked.</summary>
    public string Details { get; } = SecretRedactor.Redact(exception.ToString());

    [RelayCommand]
    private Task Copy() => UiShell.CopyAsync(Details);

    [RelayCommand]
    private void ViewLog()
    {
        dialog.Dismiss();
        shell.ShowLog();
    }

    [RelayCommand]
    private void Close() => dialog.Dismiss();
}
