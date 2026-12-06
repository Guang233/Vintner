using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Library;
using Vintner.Core.Settings;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Library;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Batch add (FR-LIB-05).</summary>
public sealed class BatchAddUiTests
{
    [Fact]
    public Task Scanning_a_folder_adds_the_selected_games() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark } });
        app.InitializeAppearance();
        var folder = Path.Combine(app.Root, "MyGames");
        void Exe(string relative, int size)
        {
            var path = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var data = LibraryTests.MinimalPe();
            Array.Resize(ref data, size);
            File.WriteAllBytes(path, data);
        }

        Exe("サクラノ詩/sakura.exe", 300_000);
        Exe("Key/Kanon/kanon.exe", 200_000);
        Exe("Key/AIR/air.exe", 200_000);
        await app.AddScriptGameAsync("Existing");

        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var page = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => page.Visible.Count == 1);

        page.ShowBatchAdd(folder);
        AppFixture.Pump();
        var dialog = (BatchAddDialogViewModel)window.GetVisualDescendantsOfType<Vintner.Views.Dialogs.BatchAddDialogView>().Single().DataContext!;
        await AppFixture.WaitUntil(() => dialog.IsDone);
        Assert.Equal(3, dialog.Rows.Count);
        Assert.Contains("找到 3 款游戏", AppFixture.VisibleTexts(window));

        dialog.Rows.Single(r => r.Title == "AIR").IsSelected = false;
        dialog.Rows.Single(r => r.Title == "サクラノ詩").Title = "サクラノ詩 -櫻の森の上を舞う-";
        Assert.Equal("添加所选（2）", dialog.AddText);
        await dialog.AddCommand.ExecuteAsync(null);

        await AppFixture.WaitUntil(() => page.Visible.Count == 3);
        var titles = (await app.Services.GetRequiredService<LibraryService>().GetAllAsync()).Select(g => g.Title).ToList();
        Assert.Contains("サクラノ詩 -櫻の森の上を舞う-", titles);
        Assert.Contains("Kanon", titles);
        Assert.DoesNotContain("AIR", titles);

        // A second scan only offers what is not in the library yet.
        page.ShowBatchAdd(folder);
        AppFixture.Pump();
        var again = (BatchAddDialogViewModel)window.GetVisualDescendantsOfType<Vintner.Views.Dialogs.BatchAddDialogView>().Last().DataContext!;
        await AppFixture.WaitUntil(() => again.IsDone);
        Assert.Equal(["AIR"], again.Rows.Select(r => r.Title));
        again.CancelCommand.Execute(null);
    });
}
