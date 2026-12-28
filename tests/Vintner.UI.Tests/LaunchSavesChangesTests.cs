using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Library;
using Vintner.ViewModels.Library;

namespace Vintner.UI.Tests;

public sealed class LaunchSavesChangesTests
{
    [Fact]
    public Task Launch_settings_changed_on_the_page_are_saved_before_the_game_starts() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Starts a shell script.");
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var game = await app.AddScriptGameAsync("Game");
        var games = app.Services.GetRequiredService<LibraryService>();
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.IsLoaded && library.Visible.Count == 1);
        library.Visible[0].ShowDetailsCommand.Execute(null);
        var detail = library.Detail!;
        var toasts = app.Services.GetRequiredService<Vintner.Services.Shell.ToastManager>();

        // Cannot be saved: says why instead of starting without it.
        detail.SelectedProfile!.EnvironmentText = "not a variable";
        await detail.LaunchCommand.ExecuteAsync(null);
        Assert.NotNull(detail.ProfileError);
        Assert.Equal(GameDetailViewModel.LaunchSettingsTabIndex, detail.SelectedTabIndex);
        Assert.True(library.Visible[0].IsIdle);

        detail.SelectedProfile.EnvironmentText = "A=1";
        await detail.LaunchCommand.ExecuteAsync(null);
        Assert.Equal("1", (await games.GetAsync(game.Id))!.DefaultProfile!.Settings.Environment!["A"]);
        Assert.Single(toasts.Toasts, t => t.Title == "已保存");
        await AppFixture.WaitUntil(() => library.Visible[0].IsIdle);

        // Nothing changed: nothing is saved.
        await detail.LaunchCommand.ExecuteAsync(null);
        Assert.Single(toasts.Toasts, t => t.Title == "已保存");
        await AppFixture.WaitUntil(() => library.Visible[0].IsIdle);
    });
}
