using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Library;
using Vintner.Core.Settings;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.Views;
using Vintner.Views.Dialogs;

namespace Vintner.UI.Tests;

/// <summary>Import and export (FR-LIB-11).</summary>
public sealed class ImportExportUiTests
{
    [Fact]
    public Task Importing_an_export_remaps_moved_game_folders() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark } });
        app.InitializeAppearance();
        await app.AddScriptGameAsync("Kanon");
        var air = await app.AddScriptGameAsync("AIR");
        var library = app.Services.GetRequiredService<LibraryService>();
        var archive = Path.Combine(app.Root, "vintner-export.zip");
        await app.Services.GetRequiredService<ILibraryArchive>().ExportAsync(archive, includeMedia: true, TestContext.Current.CancellationToken);

        // "Another computer": the games now live elsewhere and AIR is not in the library yet.
        var oldGames = Path.Combine(app.Root, "games");
        var newGames = Path.Combine(app.Root, "moved");
        Directory.Move(oldGames, newGames);
        await library.DeleteAsync(air.Id, deleteFiles: false, TestContext.Current.CancellationToken);

        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var page = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => page.Visible.Count == 1);
        var settings = app.Services.GetRequiredService<SettingsPageViewModel>();
        main.ActivePage = settings;
        AppFixture.Pump();

        await settings.ShowImportAsync(archive);
        AppFixture.Pump();
        var dialog = (ImportDialogViewModel)window.GetVisualDescendantsOfType<ImportDialogView>().Single().DataContext!;
        Assert.Equal(1, dialog.Preview.NewGames);
        Assert.Equal(1, dialog.Preview.ConflictingGames);
        Assert.Equal(2, dialog.Preview.MissingDirectories);
        var mapping = Assert.Single(dialog.Mappings);
        Assert.Equal(oldGames, mapping.From);
        mapping.To = newGames;
        var texts = AppFixture.VisibleTexts(window).ToList();
        Assert.Contains("已在游戏库中的游戏：1 款", texts);
        Assert.Contains("有 2 款游戏的目录在这台电脑上不存在。", texts);
        AppFixture.SaveDialogScreenshot(window, "import-dialog-dark-zh");

        await dialog.ImportCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => page.Visible.Count == 2);
        var games = await library.GetAllAsync(TestContext.Current.CancellationToken);
        var imported = games.Single(g => g.Title == "AIR");
        Assert.Equal(Path.Combine(newGames, "AIR"), imported.InstallDirectory);

        // Skipped: the game already in the library keeps its own record.
        Assert.Equal(Path.Combine(oldGames, "Kanon"), games.Single(g => g.Title == "Kanon").InstallDirectory);
    });
}
