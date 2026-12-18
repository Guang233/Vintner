using Microsoft.Extensions.DependencyInjection;
using Serilog.Events;
using Serilog.Parsing;
using Vintner.Bootstrap;
using Vintner.Core.Diagnostics;
using Vintner.Logging;
using Vintner.Services;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Application log, crash reports, viewer and error details (docs/02-architecture.md §6.2, §6.6).</summary>
public sealed class LoggingUiTests
{
    private const string Sample = """
        12-06 10:00:00.000 I App      : Starting Vintner 1.0.0, Linux
        12-06 10:00:01.000 W Steam    : Steam not found
        12-06 10:00:02.000 E UI       : Shown to the user as an error: disk full
        System.IO.IOException: disk full
           at Vintner.Something() in /src/Something.cs:line 12
        12-06 10:00:03.000 D Tasks    : [Task.SteamSync] scanning
        """;

    /// <summary>The hub keeps the file open for writing (File.ReadAllText would fail on Windows).</summary>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static LogEvent Event(LogEventLevel level, string category, string template, params LogEventProperty[] properties) =>
        new(DateTimeOffset.Now, level, null, new MessageTemplateParser().Parse(template),
            [new LogEventProperty("SourceContext", new ScalarValue(category)), .. properties]);

    [Fact]
    public void Entries_are_masked_and_tagged()
    {
        using var app = new AppFixture();
        using var hub = new LogHub(app.Paths.LogsDirectory);

        hub.Emit(Event(LogEventLevel.Information, "Vintner.Infrastructure.Metadata.VndbClient", "Request {Url}",
            new LogEventProperty("Url", new ScalarValue("https://api/x?api_key=abcdef123456"))));

        var line = Assert.Single(hub.Recent());
        Assert.Equal("Metadata", line.Tag);
        Assert.Equal("Request https://api/x?api_key=********", line.Message);
        Assert.Matches(@"^\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} I Metadata : Request https://api/x\?api_key=\*{8}$", ReadShared(hub.CurrentFile).Trim());
    }

    [Fact]
    public void Debug_entries_are_written_only_with_an_error()
    {
        using var app = new AppFixture();
        using var hub = new LogHub(app.Paths.LogsDirectory);
        var written = new List<LogLine>();
        hub.Written += written.Add;

        hub.Emit(Event(LogEventLevel.Debug, "Vintner.Core.Runners.RunnerInstaller", "Downloading {File}", new LogEventProperty("File", new ScalarValue("ge.tar.gz"))));
        hub.Emit(Event(LogEventLevel.Information, "Vintner.Core.Tasks.TaskQueue", "Task started"));
        Assert.DoesNotContain("Downloading", ReadShared(hub.CurrentFile), StringComparison.Ordinal);

        var error = Event(LogEventLevel.Error, "Vintner.Core.Tasks.TaskQueue", "Task failed");
        hub.Emit(new LogEvent(error.Timestamp, error.Level, new IOException("disk full"), error.MessageTemplate, error.Properties.Select(p => new LogEventProperty(p.Key, p.Value))));

        var file = LogLine.Parse(ReadShared(hub.CurrentFile)).ToList();
        Assert.Equal(["Tasks", "Log", "Runners", "Log", "Tasks"], file.Select(l => l.Tag));
        Assert.Equal("Downloading ge.tar.gz", file[2].Message);
        Assert.Equal(LogPriority.Debug, file[2].Priority);
        Assert.StartsWith("System.IO.IOException: disk full", file[4].Detail, StringComparison.Ordinal);
        Assert.Equal(5, written.Count);

        // Per-tag levels write debug entries directly.
        hub.Filter = LogFilter.Parse(LogPriority.Info, "Runners:D");
        hub.Emit(Event(LogEventLevel.Debug, "Vintner.Core.Runners.RunnerService", "Discovered"));
        Assert.Equal("Discovered", LogLine.Parse(ReadShared(hub.CurrentFile)).Last().Message);
    }

    [Fact]
    public void Parses_this_format_and_the_earlier_one()
    {
        var entries = LogLine.Parse(Sample.Replace("\r\n", "\n", StringComparison.Ordinal)).ToList();
        Assert.Equal(["I", "W", "E", "D"], entries.Select(e => e.Letter.ToString()));
        Assert.Equal("Steam", entries[1].Tag);
        Assert.EndsWith("Something.cs:line 12", entries[2].Detail, StringComparison.Ordinal);

        var old = LogLine.Parse("""
            2026-12-06 10:00:00.000 +08:00 [INF] : Starting Vintner
            Vintner: 1.0.0
            2026-12-06 10:00:01.000 +08:00 [WRN] Vintner.Core.Steam.SteamService: Steam not found
            """).ToList();
        Assert.Equal(["App", "Steam"], old.Select(e => e.Tag));
        Assert.Equal("12-06 10:00:01.000", old[1].Time);
        Assert.Equal("Vintner: 1.0.0", old[0].Detail);
    }

    [Fact]
    public void Crash_reports_keep_the_stack_and_the_recent_log()
    {
        using var app = new AppFixture();
        Exception exception;
        try
        {
            throw new InvalidOperationException("boom", new IOException("inner"));
        }
        catch (InvalidOperationException ex)
        {
            exception = ex;
        }

        var recent = new[] { LogLine.Create(DateTimeOffset.Now, LogPriority.Debug, "Steam", "token=supersecret123 scan") };
        var path = CrashReports.Write(app.Paths, exception, "unhandled exception", recent)!;

        var text = File.ReadAllText(path);
        Assert.Contains("System.InvalidOperationException: boom", text, StringComparison.Ordinal);
        Assert.Contains("---> System.IO.IOException: inner", text, StringComparison.Ordinal);
        Assert.Contains(nameof(Crash_reports_keep_the_stack_and_the_recent_log), text, StringComparison.Ordinal);
        Assert.Contains("D Steam    : token=******** scan", text, StringComparison.Ordinal);
        Assert.Equal(path, CrashReports.List(app.Paths).Single().FullName);
    }

    [Fact]
    public Task Viewer_filters_by_level_tag_and_text_and_follows_today() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        Directory.CreateDirectory(app.Paths.LogsDirectory);
        await File.WriteAllTextAsync(Path.Combine(app.Paths.LogsDirectory, "vintner-20261206.log"), Sample);
        using var hub = new LogHub(app.Paths.LogsDirectory);
        hub.Add(LogLine.Create(DateTimeOffset.Now, LogPriority.Info, "Steam", "Steam sync: imported 3"));
        CrashReports.Write(app.Paths, new InvalidOperationException("boom"), "test", hub.Recent());
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var shell = app.Services.GetRequiredService<UiShell>();
        shell.ShowDialog(dialog => new LogViewerDialogViewModel(dialog, app.Paths, shell, hub, Path.Combine(app.Paths.LogsDirectory, "vintner-20261206.log")));
        AppFixture.Pump();
        var viewer = (LogViewerDialogViewModel)window.GetVisualDescendantsOfType<Vintner.Views.Dialogs.LogViewerDialogView>().Single().DataContext!;

        Assert.Equal(3, viewer.Files.Count);
        Assert.Equal("今天（实时）", viewer.Files[0].Label);
        Assert.Contains("2026", viewer.Files[1].Label, StringComparison.Ordinal);
        Assert.EndsWith(" 的崩溃报告", viewer.Files[2].Label, StringComparison.Ordinal);
        Assert.Equal("显示 4 条，共 4 条", viewer.SummaryText);
        Assert.False(viewer.IsLive);
        viewer.SelectedLevel = viewer.Levels.Single(l => (LogPriority)l.Value == LogPriority.Warn);
        Assert.Equal("显示 2 条，共 4 条", viewer.SummaryText);
        Assert.Contains("Something.cs:line 12", viewer.Text, StringComparison.Ordinal);
        viewer.SelectedLevel = viewer.Levels[0];
        viewer.SelectedTag = viewer.Tags.Single(t => t.Label == "Tasks");
        Assert.Equal("显示 1 条，共 4 条", viewer.SummaryText);
        viewer.SelectedTag = viewer.Tags[0];
        viewer.SearchText = "disk";
        Assert.Equal("显示 1 条，共 4 条", viewer.SummaryText);
        viewer.SearchText = string.Empty;
        AppFixture.SaveDialogScreenshot(window, "log-viewer-light-zh");

        // Today's log follows new entries.
        viewer.SelectedFile = viewer.Files[0];
        Assert.True(viewer.IsLive);
        Assert.Equal("显示 1 条，共 1 条", viewer.SummaryText);
        hub.Add(LogLine.Create(DateTimeOffset.Now, LogPriority.Error, "Runners", "Download failed", "System.Net.Http.HttpRequestException: 404"));
        await AppFixture.WaitUntil(() => viewer.Entries.Count == 2);
        Assert.Contains(viewer.Tags, t => t.Label == "Runners");

        // Crash reports open with their header as one entry.
        viewer.SelectedFile = viewer.Files[^1];
        Assert.Contains("Vintner crash report", viewer.Entries[0].Message, StringComparison.Ordinal);
        viewer.CloseCommand.Execute(null);
    });

    [Fact]
    public Task Errors_offer_details_with_the_call_stack() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();

        // A failed fire-and-forget operation is shown with a "details" button; expanding the toast
        // shows the whole message and the "view log" button too.
        Task.Run(() => throw new IOException("disk full")).Forget();
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("disk full"));
        Assert.Contains("详细信息", AppFixture.VisibleTexts(window));
        Assert.DoesNotContain("查看日志", AppFixture.VisibleTexts(window));
        var toast = app.Services.GetRequiredService<Vintner.Services.Shell.ToastManager>().Toasts.Single();
        toast.ActivateCommand.Execute(null);
        AppFixture.Pump();
        Assert.True(toast.IsExpanded);
        Assert.Contains("查看日志", AppFixture.VisibleTexts(window));
        AppFixture.SaveScreenshot(window, "toast-error-expanded-light-zh");
        toast.Dismiss();

        Exception exception;
        try
        {
            throw new IOException("disk full", new UnauthorizedAccessException("read-only file system"));
        }
        catch (IOException ex)
        {
            exception = ex;
        }

        app.Services.GetRequiredService<UiShell>().ShowErrorDetails(exception);
        AppFixture.Pump();
        var details = (ErrorDetailsDialogViewModel)window.GetVisualDescendantsOfType<Vintner.Views.Dialogs.ErrorDetailsDialogView>().Single().DataContext!;
        Assert.Contains("---> System.UnauthorizedAccessException: read-only file system", details.Details, StringComparison.Ordinal);
        Assert.Contains(nameof(Errors_offer_details_with_the_call_stack), details.Details, StringComparison.Ordinal);
        AppFixture.SaveDialogScreenshot(window, "error-details-light-zh");
    });

    [Fact]
    public Task Log_levels_follow_the_settings() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var page = app.Services.GetRequiredService<Vintner.ViewModels.Pages.SettingsPageViewModel>();
        page.VerboseLogging = true;
        page.LogTags = "Steam:V Http";
        Assert.False(page.LogTagsValid);
        page.LogTags = "Steam:V ";
        await AppFixture.WaitUntil(() => app.Settings.Current.Diagnostics.VerboseLogging && app.Settings.Current.Diagnostics.LogTags == "Steam:V");

        var filter = AppHost.FilterFor(app.Settings.Current);
        Assert.Equal(LogPriority.Debug, filter.Default);
        Assert.Equal(LogPriority.Verbose, filter.For("Steam"));
        Assert.Equal("Steam:V ", page.LogTags);
    });

    [Fact]
    public void System_summary_is_one_line()
    {
        var summary = SystemInfo.Summary();
        Assert.StartsWith("Vintner ", summary, StringComparison.Ordinal);
        Assert.Contains(".NET", summary, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', summary);
    }
}
