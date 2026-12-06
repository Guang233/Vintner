using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Settings;
using Vintner.Services;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Library;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Manual and smart collections in the library (FR-LIB-07).</summary>
public sealed class CollectionUiTests
{
    [Fact]
    public Task Collections_filter_the_library() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans", Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        var library = app.Services.GetRequiredService<LibraryService>();
        var sakura = await app.AddScriptGameAsync("サクラノ詩");
        sakura.Tags = ["ADV"];
        sakura.Status = PlayStatus.Playing;
        await library.UpdateAsync(sakura);
        var witch = await app.AddScriptGameAsync("魔法使之夜");
        witch.Tags = ["ADV"];
        witch.Status = PlayStatus.Completed;
        await library.UpdateAsync(witch);
        await app.AddScriptGameAsync("Hollow Knight");

        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var page = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => page.Visible.Count == 3);

        // A smart collection through the editor: the count updates as conditions change.
        var games = await library.GetAllAsync();
        var collections = app.Services.GetRequiredService<CollectionService>();
        CollectionEditorDialogViewModel? editor = null;
        app.Services.GetRequiredService<UiShell>().ShowDialog(d => editor = new CollectionEditorDialogViewModel(d, collections, games, null, smart: true));
        AppFixture.Pump();
        editor!.Name = "进行中的 ADV";
        var rule = editor.Rules.Single();
        rule.SelectedField = rule.Fields.Single(f => (RuleField)f.Value == RuleField.Tag);
        rule.Value = "adv";
        Assert.Equal(2, editor.MatchCount);
        editor.AddRuleCommand.Execute(null);
        var status = editor.Rules[1];
        status.SelectedField = status.Fields.Single(f => (RuleField)f.Value == RuleField.Status);
        status.SelectedChoice = status.Choices.Single(c => (string)c.Value == nameof(PlayStatus.Playing));
        Assert.Equal(1, editor.MatchCount);
        Assert.Contains("符合的游戏：1 款", AppFixture.VisibleTexts(window));
        await editor.SaveCommand.ExecuteAsync(null);

        // A manual collection through a game's "Collections…" dialog.
        var hollow = page.Visible.Single(v => v.Title == "Hollow Knight");
        hollow.ManageCollectionsCommand.Execute(null);
        AppFixture.Pump();
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("还没有收藏夹，可以在下面新建。"));
        var membership = (CollectionMembershipDialogViewModel)window.GetVisualDescendantsOfType<Vintner.Views.Dialogs.CollectionMembershipDialogView>().Single().DataContext!;
        membership.NewName = "动作";
        await membership.CreateCommand.ExecuteAsync(null);
        membership.CloseCommand.Execute(null);

        await AppFixture.WaitUntil(() => page.Filters.Count(f => f.IsCollection) == 2);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "library-collections-dark-zh");
        Assert.Contains("进行中的 ADV", AppFixture.VisibleTexts(window));

        page.SelectedFilter = page.Filters.Single(f => f.Label == "进行中的 ADV");
        Assert.Equal(["サクラノ詩"], page.Visible.Select(v => v.Title));
        page.SelectedFilter = page.Filters.Single(f => f.Label == "动作");
        Assert.Equal(["Hollow Knight"], page.Visible.Select(v => v.Title));

        // A game that now matches the rule appears without reselecting.
        page.SelectedFilter = page.Filters.Single(f => f.Label == "进行中的 ADV");
        witch.Status = PlayStatus.Playing;
        await library.UpdateAsync(witch);
        await AppFixture.WaitUntil(() => page.Visible.Count == 2);

        // Deleting a collection falls back to "All".
        var smart = page.SelectedFilter;
        await collections.DeleteAsync(smart.Collection!.Id);
        await AppFixture.WaitUntil(() => page.Filters.Count(f => f.IsCollection) == 1);
        Assert.Equal(LibraryFilter.All, page.SelectedFilter.Value);
        Assert.Equal(3, page.Visible.Count);
    });
}
