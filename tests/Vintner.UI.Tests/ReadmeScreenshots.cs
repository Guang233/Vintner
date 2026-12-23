using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>
/// Takes the screenshots of the README, with a library made up for them. Only runs when
/// <c>VINTNER_README_ART</c> names a directory with <c>games.json</c> and the games' pictures
/// (<c>&lt;id&gt;-cover.jpg</c>, <c>-hero.jpg</c>, <c>-logo.png</c>); see CONTRIBUTING.md.
/// </summary>
public sealed class ReadmeScreenshots
{
    private sealed record Entry(int Id, string Title, string Description, List<string> Developers, string Release, List<string> Tags);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly PlayStatus[] Statuses = [PlayStatus.Playing, PlayStatus.Completed, PlayStatus.Playing, PlayStatus.OnHold, PlayStatus.NotStarted];

    private static async Task<(AppFixture App, MainWindow Window)> StartAsync(string art, ThemeMode theme)
    {
        var app = new AppFixture();
        app.AddFakeRunners();
        foreach (var program in new[] { "gamescope", "mangohud" })
        {
            await File.WriteAllTextAsync(Path.Combine(app.Root, "bin", program), string.Empty);
        }

        app.Services.GetRequiredService<Core.Runners.RunnerService>().Refresh();
        await app.ApplySettingsAsync(s => s with { Language = "en", Prefixes = s.Prefixes with { Directory = "/games/prefixes" }, Appearance = s.Appearance with { Theme = theme, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        var window = new MainWindow { DataContext = app.Services.GetRequiredService<MainWindowViewModel>(), Width = 1280, Height = 800 };
        window.SetRenderScaling(1.5);
        window.Show();
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.IsLoaded);

        var entries = JsonSerializer.Deserialize<List<Entry>>(await File.ReadAllTextAsync(Path.Combine(art, "games.json")), Json)!;
        var games = app.Services.GetRequiredService<LibraryService>();
        var sessions = app.Services.GetRequiredService<IPlaySessionRepository>();
        var random = new Random(11);
        foreach (var (entry, index) in entries.Where(e => File.Exists(Path.Combine(art, $"{e.Id}-cover.jpg"))).Select((e, i) => (e, i)))
        {
            MediaRef? Picture(string name) =>
                Path.Combine(art, $"{entry.Id}-{name}") is var path && File.Exists(path) ? new MediaRef { LocalPath = path, Source = "Steam" } : null;
            var game = await app.AddScriptGameAsync(entry.Title, translated: entry.Title.StartsWith("Narcissu", StringComparison.Ordinal));
            game.Description = entry.Description;
            game.Developers = entry.Developers;
            game.ReleaseDate = DateTime.Parse(entry.Release, System.Globalization.CultureInfo.InvariantCulture).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            game.Tags = entry.Tags;
            game.Cover = Picture("cover.jpg");
            game.Hero = Picture("hero.jpg");
            game.Logo = Picture("logo.png");
            game.Status = Statuses[index % Statuses.Length];
            game.IsFavorite = index is 0 or 5;
            game.MetadataStatus = MetadataStatus.Matched;
            await games.UpdateAsync(game);
            for (var day = 1 + index; day < 330 && index % 5 != 4; day += 2 + index + random.Next(14))
            {
                var start = new DateTimeOffset(DateTime.Today.AddDays(-day).AddHours(18 + random.Next(5)).AddMinutes(random.Next(60)));
                var minutes = 25 + random.Next(130);
                await sessions.CompleteAsync(new PlaySession
                {
                    GameId = game.Id,
                    StartedAt = start,
                    EndedAt = start.AddMinutes(minutes),
                    LastHeartbeatAt = start.AddMinutes(minutes),
                    DurationSeconds = minutes * 60,
                    State = SessionState.Completed,
                });
            }

            await games.RefreshAsync(game.Id);
        }

        await AppFixture.WaitUntil(() => library.Visible.Count >= 9 && library.Visible.All(v => v.HasCoverImage));
        AppFixture.Pump();
        return (app, window);
    }

    private static string? Art => Environment.GetEnvironmentVariable("VINTNER_README_ART");

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public Task Library(string theme) => Ui.Run(async () =>
    {
        Assert.SkipUnless(Art is not null, "Only for new screenshots.");
        var (app, window) = await StartAsync(Art!, theme == "dark" ? ThemeMode.Dark : ThemeMode.Light);
        using var _ = app;
        await SaveAsync(window, "library-" + theme);
    });

    [Fact]
    public Task Pages() => Ui.Run(async () =>
    {
        Assert.SkipUnless(Art is not null, "Only for new screenshots.");
        var (app, window) = await StartAsync(Art!, ThemeMode.Dark);
        using var _ = app;
        var main = (MainWindowViewModel)window.DataContext!;
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();

        library.Visible.Single(v => v.Title == "Battle for Wesnoth").ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.HasHeroImage == true);
        await SaveAsync(window, "game");

        var item = library.Visible.Single(v => v.Title.StartsWith("Narcissu", StringComparison.Ordinal));
        var logs = app.Services.GetRequiredService<LaunchLogStore>().DirectoryFor(item.Id);
        Directory.CreateDirectory(logs);
        var day = DateTime.Today.AddDays(-1).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(Path.Combine(logs, day + "-201500.log"), """
            === Vintner launch log ===
            Runner:    wine-11.23-staging-amd64 (wine:managed:wine-11.23-staging-amd64) at ~/.local/share/vintner/runners/wine/wine-11.23-staging-amd64
            === Output ===
            === Ended: reason=Exited, exit code=0, ran for 01:42:10, played=01:42:05 ===
            """);
        await File.WriteAllTextAsync(Path.Combine(logs, day + "-221000.log"), """
            === Vintner launch log ===
            Runner:    GE-Proton11-16 (proton:managed:GE-Proton11-16) at ~/.local/share/vintner/runners/proton/GE-Proton11-16
            Prefix:    ~/.local/share/vintner/prefixes/Narcissu 1st & 2nd (64-bit)
            === Output ===
            0124:err:module:import_dll Library d3dx9_43.dll (which is needed by L"Z:\\games\\Narcissu\\game.exe") not found
            wine: Unhandled page fault on read access to 00000000 at address 0040123A (thread 0124), starting debugger...
            === Ended: reason=Exited, exit code=5, ran for 00:00:04, played=00:00:03 ===
            """);
        app.Services.GetRequiredService<GameActions>().ShowDetails(item.Id);
        await AppFixture.WaitUntil(() => library.Detail is { Runtime.CurrentRunner: not null } detail && detail.Item.Id == item.Id);
        library.Detail!.ShowRuntime();
        await SaveAsync(window, "runtime");
        library.Detail.ShowLogs();
        await AppFixture.WaitUntil(() => library.Detail.Findings.Count >= 3);
        await SaveAsync(window, "logs");

        var stats = app.Services.GetRequiredService<StatsPageViewModel>();
        main.ActivePage = stats;
        await AppFixture.WaitUntil(() => stats.IsLoaded);
        stats.Range = 3;
        await AppFixture.WaitUntil(() => stats.Report?.Period.Days > 200);
        await SaveAsync(window, "stats");
    });

    private static async Task SaveAsync(TopLevel window, string name)
    {
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(100); // pictures arrive
            AppFixture.Pump();
        }

        AppFixture.SaveScreenshot(window, "readme-" + name);
    }
}
