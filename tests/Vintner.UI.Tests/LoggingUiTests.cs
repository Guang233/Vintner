using Microsoft.Extensions.DependencyInjection;
using Serilog.Events;
using Serilog.Parsing;
using Vintner.Bootstrap;
using Vintner.Core.Diagnostics;
using Vintner.Services;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Application log: masking, viewer, error reporting (docs/02-architecture.md §6.2, §6.6).</summary>
public sealed class LoggingUiTests
{
    private const string Sample = """
        2026-12-06 10:00:00.000 +08:00 [INF] Vintner.Program: Starting Vintner
        Vintner: 1.0.0
        OS: Linux
        2026-12-06 10:00:01.000 +08:00 [WRN] Vintner.Core.Steam.SteamService: Steam not found
        2026-12-06 10:00:02.000 +08:00 [ERR] Vintner.Services.UiShell: Operation failed
        System.IO.IOException: disk full
           at Vintner.Something()
        2026-12-06 10:00:03.000 +08:00 [DBG] Vintner.Core.Tasks.TaskQueue: detail
        """;

    [Fact]
    public void Log_files_are_masked()
    {
        var formatter = new RedactingFormatter("[{Level:u3}] {Message:lj}{NewLine}");
        var parser = new MessageTemplateParser();
        var logEvent = new LogEvent(DateTimeOffset.Now, LogEventLevel.Information, null, parser.Parse("Request {Url}"),
            [new LogEventProperty("Url", new ScalarValue("https://api/x?api_key=abcdef123456"))]);
        using var output = new StringWriter();

        formatter.Format(logEvent, output);

        Assert.Equal("[INF] Request https://api/x?api_key=********" + Environment.NewLine, output.ToString());
    }

    [Fact]
    public void Entries_group_exception_lines()
    {
        var entries = LogViewerDialogViewModel.Parse(Sample.Replace("\r\n", "\n", StringComparison.Ordinal)).ToList();

        Assert.Equal(["INF", "WRN", "ERR", "DBG"], entries.Select(e => e.Level));
        Assert.Contains("OS: Linux", entries[0].Text, StringComparison.Ordinal);
        Assert.EndsWith("at Vintner.Something()", entries[2].Text, StringComparison.Ordinal);
    }

    [Fact]
    public Task Errors_link_to_the_log_viewer() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        Directory.CreateDirectory(app.Paths.LogsDirectory);
        await File.WriteAllTextAsync(Path.Combine(app.Paths.LogsDirectory, "vintner-20261206.log"), Sample);
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();

        // A failed fire-and-forget operation is shown, with a "view log" button.
        Task.FromException(new IOException("disk full")).Forget();
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("disk full"));
        Assert.Contains("查看日志", AppFixture.VisibleTexts(window));

        app.Services.GetRequiredService<UiShell>().ShowLog();
        AppFixture.Pump();
        var viewer = (LogViewerDialogViewModel)window.GetVisualDescendantsOfType<Vintner.Views.Dialogs.LogViewerDialogView>().Single().DataContext!;
        Assert.Equal("显示 4 / 4 条", viewer.SummaryText);
        viewer.SelectedLevel = viewer.Levels.Single(l => (LogLevelFilter)l.Value == LogLevelFilter.Warnings);
        Assert.Equal("显示 2 / 4 条", viewer.SummaryText);
        Assert.Contains("disk full", viewer.Text, StringComparison.Ordinal);
        viewer.SelectedLevel = viewer.Levels[0];
        viewer.SearchText = "steam";
        Assert.Equal("显示 1 / 4 条", viewer.SummaryText);
        Assert.Contains("应用日志", AppFixture.VisibleTexts(window));
    });

    [Fact]
    public Task Verbose_logging_follows_the_setting() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        var page = app.Services.GetRequiredService<Vintner.ViewModels.Pages.SettingsPageViewModel>();
        page.VerboseLogging = true;
        await AppFixture.WaitUntil(() => app.Settings.Current.Diagnostics.VerboseLogging);
        AppHost.ApplyLogLevel(app.Settings.Current);
        Assert.Equal(LogEventLevel.Debug, AppHost.LogLevel.MinimumLevel);
    });

    [Fact]
    public void System_info_names_the_platform()
    {
        using var app = new AppFixture();
        var info = SystemInfo.Format(app.Paths);
        Assert.Contains(".NET", info, StringComparison.Ordinal);
        Assert.Contains(app.Paths.DataDirectory, info, StringComparison.Ordinal);
    }
}
