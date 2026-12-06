using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Platform;
using Vintner.Services;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Command line and single instance (FR-LIB-10).</summary>
public sealed class CommandLineUiTests
{
    [Fact]
    public async Task A_second_start_forwards_its_command()
    {
        var channel = "vintner-test-" + Guid.NewGuid().ToString("N")[..12];
        var received = new TaskCompletionSource<AppCommand>();
        Assert.False(SingleInstance.TryForward(channel, new AppCommand(AppCommandKind.Show), TimeSpan.FromMilliseconds(100)));

        using var instance = new SingleInstance(channel, c =>
        {
            received.TrySetResult(c);
            return Task.CompletedTask;
        });
        instance.Start();

        var sent = new AppCommand(AppCommandKind.Launch, "サクラノ詩");
        var forwarded = false;
        for (var i = 0; i < 50 && !forwarded; i++)
        {
            forwarded = SingleInstance.TryForward(channel, sent, TimeSpan.FromMilliseconds(200));
        }

        Assert.True(forwarded);
        Assert.Equal(sent, await received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public Task Commands_open_and_launch_games_by_title() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var game = await app.AddScriptGameAsync("Quick Game", "sleep 1");
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.IsLoaded);
        main.ActivePage = app.Services.GetRequiredService<Vintner.ViewModels.Pages.StatsPageViewModel>();
        var handler = app.Services.GetRequiredService<AppCommandHandler>();

        await handler.HandleAsync(AppCommand.Parse(["open", "quick", "game"]));
        await AppFixture.WaitUntil(() => main.ActivePage == library && library.Detail?.Item.Id == game.Id);

        await handler.HandleAsync(AppCommand.Parse(["launch", "No Such Game"]));
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Any(t => t.Contains("No Such Game", StringComparison.Ordinal)));

        if (OperatingSystem.IsLinux())
        {
            await handler.HandleAsync(AppCommand.Parse(["launch", game.Id.ToString()]));
            var item = library.Visible.Single();
            await AppFixture.WaitUntil(() => item.IsRunning);
            await AppFixture.WaitUntil(() => item.IsIdle, seconds: 30);
        }
    });
}
