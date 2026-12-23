using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Detection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;
using Vintner.Services;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Library;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>
/// Library UI: rendering with real data and an end-to-end launch. Kept in its own class;
/// xUnit runs classes in parallel, but all bodies are dispatched to the single UI thread.
/// </summary>
public sealed class LibraryTests
{
    private static async Task<(AppFixture App, MainWindow Window, LibraryPageViewModel Library)> StartAsync(
        string language = "zh-Hans", ThemeMode theme = ThemeMode.Dark)
    {
        var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = language, Appearance = s.Appearance with { Theme = theme, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        var window = new MainWindow { DataContext = app.Services.GetRequiredService<MainWindowViewModel>() };
        window.Show();
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.IsLoaded);
        return (app, window, library);
    }

    [Fact]
    public Task Tag_chips_narrow_the_grid_to_games_with_every_ticked_tag() => Ui.Run(async () =>
    {
        var (app, window, library) = await StartAsync(theme: ThemeMode.Light);
        using var _ = app;
        var service = app.Services.GetRequiredService<LibraryService>();
        await app.AddScriptGameAsync("Plain");
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        foreach (var (title, tags) in new (string Title, List<string> Tags)[] { ("サクラノ詩", ["ADV", "Galgame"]), ("魔法使之夜", ["ADV"]), ("Celeste", ["Platformer"]) })
        {
            var game = await app.AddScriptGameAsync(title);
            game.Tags = [.. tags];
            await service.UpdateAsync(game);
        }

        await AppFixture.WaitUntil(() => library.TagChips.Count == 3);
        Assert.Equal("ADV", library.TagChips[0].Name); // most used first
        library.TagChips[0].IsSelected = true;
        await AppFixture.WaitUntil(() => library.Visible.Count == 2);
        library.TagChips.Single(c => c.Name == "Galgame").IsSelected = true;
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        Assert.Equal("サクラノ詩", library.Visible[0].Title);
        window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "SearchBox").Focus();
        AppFixture.Pump();
        await Task.Delay(300, TestContext.Current.CancellationToken); // the ring's transition
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "library-tags-light-zh");

        library.TagChips[0].IsSelected = false;
        library.TagChips.Single(c => c.Name == "Galgame").IsSelected = false;
        await AppFixture.WaitUntil(() => library.Visible.Count == 4);
    });

    [Fact]
    public Task Grid_and_list_views_show_games() => Ui.Run(async () =>
    {
        var (app, window, library) = await StartAsync();
        using var _ = app;
        await app.AddScriptGameAsync("Hollow Knight");
        await app.AddScriptGameAsync("サクラノ詩");
        var favorite = await app.AddScriptGameAsync("Stardew Valley");
        await app.AddScriptGameAsync("Windows Only Game", translated: true);
        favorite.IsFavorite = true;
        await app.Services.GetRequiredService<LibraryService>().UpdateAsync(favorite);
        await AppFixture.WaitUntil(() => library.Visible.Count == 4);

        AppFixture.SaveScreenshot(window, "library-grid-dark-zh");
        var texts = AppFixture.VisibleTexts(window).ToList();
        Assert.Contains("サクラノ詩", texts);
        Assert.Contains("尚未游玩", texts);

        library.SearchText = "stardew";
        AppFixture.Pump();
        Assert.Equal(["Stardew Valley"], library.Visible.Select(v => v.Title));

        library.SearchText = "nothing is called this";
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "library-no-results-dark-zh");
        Assert.Contains("没有符合条件的游戏", AppFixture.VisibleTexts(window));

        library.SearchText = string.Empty;
        library.SelectedFilter = library.Filters.Single(f => (LibraryFilter)f.Value == LibraryFilter.Favorites);
        AppFixture.Pump();
        Assert.Single(library.Visible);

        library.SelectedFilter = library.Filters[0];
        library.IsListView = true;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "library-list-dark-zh");
    });

    [Fact]
    public Task Detail_page_shows_all_tabs() => Ui.Run(async () =>
    {
        var (app, window, library) = await StartAsync("en", ThemeMode.Light);
        using var _ = app;
        var game = await app.AddScriptGameAsync("Celeste");
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);

        library.Visible[0].ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail is not null);
        AppFixture.SaveScreenshot(window, "detail-overview-light-en");
        Assert.Contains("Celeste", AppFixture.VisibleTexts(window));

        var tabs = window.GetVisualDescendantsOfType<TabControl>().Single();
        tabs.SelectedIndex = 2;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-launch-settings-light-en");
        Assert.Contains("Launch options", AppFixture.VisibleTexts(window));

        library.Detail!.BackCommand.Execute(null);
        AppFixture.Pump();
        Assert.Null(library.Detail);
        Assert.Equal(game.Id, library.Visible[0].Id);
    });

    [Fact]
    public Task Add_dialog_names_the_kind_of_a_windows_game() => Ui.Run(async () =>
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a PE executable is a native game.");
        var (app, window, _) = await StartAsync();
        using var __ = app;
        var dir = Path.Combine(app.Root, "Some Windows Game");
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "Game.exe");
        await File.WriteAllBytesAsync(exe, MinimalPe());
        var detection = GameDetector.Detect(exe, isWindowsHost: false);

        app.Services.GetRequiredService<UiShell>().ShowDialog(d => new AddGameDialogViewModel(d, detection, _ => Task.CompletedTask));
        AppFixture.Pump();

        window.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText == Vintner.Localization.Localizer.Instance["Placeholder.GameTitle"]).Focus();
        await Task.Delay(500, TestContext.Current.CancellationToken);
        AppFixture.SaveDialogScreenshot(window, "add-dialog-dark-zh");

        Assert.Equal(GameKind.Translated, detection.Kind);
        Assert.Contains("Windows（Proton/Wine）", AppFixture.VisibleTexts(window));
    });

    [Fact]
    public Task A_crashing_game_leads_to_its_diagnosed_launch_log() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "End-to-end launch uses a shell script.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        await app.AddScriptGameAsync("Broken Game", """
            echo "Traceback (most recent call last):"
            echo '  File "game/script.py", line 3, in <module>'
            echo "ValueError: broken save data" >&2
            sleep 1.5
            exit 3
            """);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var item = library.Visible[0];

        await item.LaunchCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => item.IsRunning);
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("「Broken Game」异常退出"), seconds: 30);
        Assert.Contains("Python 报错：ValueError: broken save data", AppFixture.VisibleTexts(window));

        app.Services.GetRequiredService<GameActions>().ShowLogs(item.Id);
        await AppFixture.WaitUntil(() => library.Detail is { HasFindings: true });
        var detail = library.Detail!;
        Assert.Equal(GameDetailViewModel.LogsTabIndex, detail.SelectedTabIndex);
        Assert.Equal("Python 报错：ValueError: broken save data", detail.Findings[0].Message);
        Assert.Contains("=== Diagnosis ===", detail.LogContent, StringComparison.Ordinal);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-logs-crash-dark-zh");
    });

    [Fact]
    public Task Findings_offer_the_remedies_as_buttons() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        app.AddFakeRunners();
        var game = await app.AddScriptGameAsync("千恋万花", translated: true);
        await File.WriteAllBytesAsync(Path.Combine(game.InstallDirectory, "font.ttf"), [1, 2, 3], TestContext.Current.CancellationToken);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var logs = app.Services.GetRequiredService<Vintner.Core.Launching.LaunchLogStore>().DirectoryFor(game.Id);
        Directory.CreateDirectory(logs);
        await File.WriteAllTextAsync(Path.Combine(logs, "20261220-195236.log"), """
            === Output ===
            0024:err:module:import_dll Library d3dx9_43.dll (which is needed by L"Z:\\games\\vn\\game.exe") not found
            013c:trace:msgbox:MSGBOX_OnInit L"Member \"KAGWindow_config\" does not exist"
            === Ended: reason=Exited, exit code=0, ran for 00:00:14, played=00:00:10 ===
            """, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(logs, "20261221-142958.log"), """
            === Output ===
            wine: Unhandled page fault on read access to 007AD930 at address 7BCFD44C (thread 0140), starting debugger...
            === Ended: reason=Exited, exit code=0, ran for 00:00:09, played=00:00:05 ===
            """, TestContext.Current.CancellationToken);

        app.Services.GetRequiredService<GameActions>().ShowLogs(game.Id);
        await AppFixture.WaitUntil(() => library.Detail is { HasFindings: true, Logs.Count: 2 });
        var detail = library.Detail!;
        detail.SelectedLog = detail.Logs.Single(l => l.Info.Path.EndsWith("142958.log", StringComparison.Ordinal));
        Assert.Equal(["更换运行器", "调试启动"], Assert.Single(detail.Findings).Actions.Select(a => a.Label));
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-logs-remedies-crash-dark-zh");

        detail.SelectedLog = detail.Logs.Single(l => l.Info.Path.EndsWith("195236.log", StringComparison.Ordinal));
        Assert.Equal(["安装 d3dx9"], detail.Findings[0].Actions.Select(a => a.Label));
        Assert.Contains("KAGWindow_config", detail.Findings[1].Message, StringComparison.Ordinal);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-logs-remedies-dark-zh");

        // The folder's name is not ASCII: the runtime tab offers the English path; the game has a font.
        await AppFixture.WaitUntil(() => detail.Runtime!.HasGameFonts);
        Assert.True(detail.Runtime!.OffersAsciiPath);
        await File.WriteAllTextAsync(Path.Combine(logs, "20261222-215847.log"), """
            === Output ===
            018c:err:module:import_dll Library S:\galgame\ӣȷ\filter.dll (which is needed by L"S:\\galgame\\\6a31\82b1\\Sakura.exe") not found
            === Ended: reason=Exited, exit code=0, ran for 00:00:10, played=00:00:08 ===
            """, TestContext.Current.CancellationToken);
        detail.ShowLogs();
        detail.SelectedLog = detail.Logs.Single(l => l.Info.Path.EndsWith("215847.log", StringComparison.Ordinal));
        Assert.Equal(["改用英文路径启动"], Assert.Single(detail.Findings).Actions.Select(a => a.Label));
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-logs-path-dark-zh");
        detail.SelectedLog = detail.Logs.Single(l => l.Info.Path.EndsWith("195236.log", StringComparison.Ordinal));

        detail.Findings[1].Actions.Single().Command.Execute(null);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-runtime-ascii-path-dark-zh");
        Assert.Equal(GameDetailViewModel.RuntimeTabIndex, detail.SelectedTabIndex);

        await AppFixture.WaitUntil(() => detail.Runtime!.Prefix is not null);
        detail.Findings[0].Actions.Single().Command.Execute(null);
        var tasks = app.Services.GetRequiredService<Vintner.Core.Tasks.TaskQueue>();
        await AppFixture.WaitUntil(() => tasks.Tasks.Count > 0);
    });

    [Fact]
    public Task A_failure_after_a_change_of_runner_offers_the_last_good_one() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        app.AddFakeRunners();
        app.Services.GetRequiredService<Vintner.Core.Runners.RunnerService>().Refresh();
        var game = await app.AddScriptGameAsync("千恋万花", translated: true);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var logs = app.Services.GetRequiredService<Vintner.Core.Launching.LaunchLogStore>().DirectoryFor(game.Id);
        Directory.CreateDirectory(logs);
        Task Log(string name, string runner, string ended) => File.WriteAllTextAsync(
            Path.Combine(logs, name + ".log"),
            $"Runner:    {runner}\n=== Output ===\n=== Ended: reason=Exited, exit code=0, {ended} ===\n",
            TestContext.Current.CancellationToken);
        await Log("20261220-200000", "Old Proton [GE-Proton10-1] (proton:steam:Old Proton) at /x", "ran for 00:20:02, played=00:20:00");
        await Log("20261220-210000", "GE-Proton11-16 (proton:managed:GE-Proton11-16) at /x", "ran for 00:00:06, played=00:00:04");

        app.Services.GetRequiredService<GameActions>().ShowLogs(game.Id);
        await AppFixture.WaitUntil(() => library.Detail is { Runtime.CurrentRunner: not null, Findings.Count: 2 });
        var detail = library.Detail!;
        Assert.Contains("GE-Proton10-1 已经不在本机上", detail.Findings[0].Message, StringComparison.Ordinal);
        Assert.Equal(["下载运行器"], detail.Findings[0].Actions.Select(a => a.Label));

        await Log("20261221-200000", "Proton 9.0 (Beta) (proton:steam:Proton 9.0 (Beta)) at /x", "ran for 00:20:02, played=00:20:00");
        await Log("20261221-210000", "GE-Proton11-16 (proton:managed:GE-Proton11-16) at /x", "ran for 00:00:06, played=00:00:04");
        var runtime = detail.Runtime!;
        await runtime.SwitchRunnerAsync(runtime.InstalledRunners.Single(r => r.Id == "proton:managed:GE-Proton11-16"), () => { });
        await AppFixture.WaitUntil(() => runtime.CurrentRunner?.Id == "proton:managed:GE-Proton11-16");
        detail.RefreshLogsCommand.Execute(null);
        detail.SelectedLog = detail.Logs[0];

        Assert.Equal(2, detail.Findings.Count);
        Assert.Contains("用的是 Proton 9.0 (Beta)。这次启动用的是 GE-Proton11-16。", detail.Findings[0].Message, StringComparison.Ordinal);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-logs-last-runner-dark-zh");

        Assert.Equal("换回 Proton 9.0 (Beta)", Assert.Single(detail.Findings[0].Actions).Label);
        detail.Findings[0].Actions[0].Command.Execute(null);
        await AppFixture.WaitUntil(() => detail.Findings.Count == 1);
        Assert.Equal("proton:steam:Proton 9.0 (Beta)", runtime.CurrentRunner!.Id);
        Assert.Contains("已换回 Proton 9.0 (Beta)", AppFixture.VisibleTexts(window));
        AppFixture.SaveScreenshot(window, "detail-logs-last-runner-done-dark-zh");
    });

    [Fact]
    public Task A_moved_game_is_found_again_with_everything_recorded_about_it() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses a shell script as game.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        var actions = app.Services.GetRequiredService<GameActions>();
        var game = await app.AddScriptGameAsync("Moved Game");
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var to = Path.Combine(app.Root, "elsewhere", "New Name");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        Directory.Move(game.InstallDirectory, to);

        actions.ShowDetails(game.Id);
        await AppFixture.WaitUntil(() => library.Detail is not null);
        var detail = library.Detail!;
        Assert.True(detail.IsFolderMissing);
        AppFixture.Pump();
        window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "重新定位").BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-folder-missing-dark-zh");

        // The folder above is as good.
        await actions.RelocateAsync(game.Id, Path.GetDirectoryName(to)!);
        await AppFixture.WaitUntil(() => detail.InstallDirectory == to);
        Assert.False(detail.IsFolderMissing);

        // A folder without the game: the user decides.
        var other = Directory.CreateDirectory(Path.Combine(app.Root, "empty")).FullName;
        await actions.RelocateAsync(game.Id, other);
        AppFixture.Pump();
        AppFixture.SaveDialogScreenshot(window, "relocate-not-found-dark-zh");
        Assert.Equal(to, detail.InstallDirectory);
        var dialogs = app.Services.GetRequiredService<Vintner.Services.Shell.DialogManager>();
        await Assert.IsType<ConfirmDialogViewModel>(Assert.Single(dialogs.Open).Content).ConfirmCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => library.Detail is { SelectedTabIndex: GameDetailViewModel.LaunchSettingsTabIndex } shown && shown.InstallDirectory == other);
    });

    [Fact]
    public Task Registry_saves_are_listed_and_keys_can_be_added() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes are Linux-only.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        app.AddFakeRunners();
        app.Services.GetRequiredService<Vintner.Core.Runners.RunnerService>().Refresh();
        var game = await app.AddScriptGameAsync("planetarian", translated: true);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var prefix = await app.Services.GetRequiredService<Vintner.Core.Prefixes.PrefixService>().EnsureForGameAsync(game);
        Directory.CreateDirectory(Path.Combine(prefix.Path, "drive_c", "users", "steamuser"));
        await File.WriteAllTextAsync(Path.Combine(prefix.Path, "user.reg"), """
            [Software\\VisualArts\\SiglusEngine\\planetarian \[HD Edition\]] 1797909556
            "a"=dword:00000001
            "b"="x"

            [Software\\Other Company\\Other Game] 1797909556
            "window"=dword:00000001
            """, TestContext.Current.CancellationToken);

        actions().ShowDetails(game.Id);
        await AppFixture.WaitUntil(() => library.Detail is not null);
        var detail = library.Detail!;
        detail.ShowSaves();
        await detail.Saves.AddRegistryKeyCommand.ExecuteAsync(null);
        var dialogs = app.Services.GetRequiredService<Vintner.Services.Shell.DialogManager>();
        var add = Assert.IsType<RegistryKeyDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.Equal([@"Software\Other Company\Other Game", @"Software\VisualArts\SiglusEngine"], add.Keys);
        add.Key = @"HKEY_LOCAL_MACHINE\Software\X";
        Assert.True(add.IsRefused);
        AppFixture.Pump();
        AppFixture.SaveDialogScreenshot(window, "saves-registry-dialog-dark-zh");
        add.SelectedKey = add.Keys[1];
        Assert.False(add.IsRefused);
        await add.AddCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => detail.Saves.Locations.Count == 1);
        Assert.Equal("2 个值", detail.Saves.Locations[0].Detail);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-saves-registry-dark-zh");

        GameActions actions() => app.Services.GetRequiredService<GameActions>();
    });

    [Fact]
    public Task Launch_errors_lead_to_where_they_are_fixed() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        var main = (MainWindowViewModel)window.DataContext!;
        var toasts = app.Services.GetRequiredService<Vintner.Services.Shell.ToastManager>();
        await app.AddScriptGameAsync("Windows Game", translated: true);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);

        // Nothing installed that could run it.
        await library.Visible[0].LaunchCommand.ExecuteAsync(null);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "launch-error-no-runner-dark-zh");
        toasts.Toasts.Last(t => t.PrimaryAction?.Label == "下载运行器").PrimaryAction!.Run();
        Assert.True(Assert.IsType<Vintner.ViewModels.Runtime.RuntimePageViewModel>(main.ActivePage).IsDownloadsTab);

        // The program is gone.
        var native = await app.AddScriptGameAsync("Moved Game");
        await AppFixture.WaitUntil(() => library.Visible.Count == 2);
        Directory.Delete(native.InstallDirectory, recursive: true);
        await app.Services.GetRequiredService<GameActions>().LaunchAsync(native.Id, null);
        await AppFixture.WaitUntil(() => toasts.Toasts.Any(t => t.PrimaryAction?.Label == "重新定位"));
        Directory.CreateDirectory(native.InstallDirectory);
        await app.Services.GetRequiredService<GameActions>().LaunchAsync(native.Id, null);
        toasts.Toasts.Last(t => t.PrimaryAction?.Label == "检查启动设置").PrimaryAction!.Run();
        await AppFixture.WaitUntil(() => library.Detail?.Item.Id == native.Id);
        Assert.Same(library, main.ActivePage);
        Assert.Equal(GameDetailViewModel.LaunchSettingsTabIndex, library.Detail!.SelectedTabIndex);

        // The same from the other notifications.
        main.ActivePage = main.Pages[1];
        app.Services.GetRequiredService<GameActions>().ShowLogs(native.Id);
        Assert.Same(library, main.ActivePage);
    });

    [Fact]
    public Task Saves_found_after_playing_are_confirmed_backed_up_and_restored() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "End-to-end launch uses a shell script.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        var saves = app.Services.GetRequiredService<Vintner.Core.Saves.SaveBackupService>();
        saves.Attach();
        await app.AddScriptGameAsync("Saving Game", "mkdir -p savedata config; sleep 1.5; echo progress > savedata/slot1.dat; echo x=1 > config/game.ini");
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var item = library.Visible[0];

        await item.LaunchCommand.ExecuteAsync(null);
        var toasts = app.Services.GetRequiredService<Vintner.Services.Shell.ToastManager>();
        await AppFixture.WaitUntil(() => toasts.Toasts.Any(t => t.Title == "找到《Saving Game》可能的存档"), seconds: 30);
        toasts.Toasts.Single(t => t.Title == "找到《Saving Game》可能的存档").PrimaryAction!.Run();
        await AppFixture.WaitUntil(() => library.Detail is { Saves.HasCandidates: true });
        var detail = library.Detail!;
        Assert.Equal(GameDetailViewModel.SavesTabIndex, detail.SelectedTabIndex);
        Assert.Equal(["config", "savedata"], detail.Saves.Candidates.Select(c => c.Name));
        Assert.Equal([true, false], detail.Saves.Candidates.Select(c => c.IsDoubtful));

        await detail.Saves.Candidates[1].ConfirmCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => detail.Saves.Backups.Count == 1);
        Assert.Equal("savedata", Assert.Single(detail.Saves.Locations).Name);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-saves-dark-zh");

        var slot = Path.Combine(item.Game.InstallDirectory, "savedata", "slot1.dat");
        await File.WriteAllTextAsync(slot, "lost");
        detail.Saves.Backups[0].RestoreCommand.Execute(null);
        AppFixture.Pump();
        var dialogs = app.Services.GetRequiredService<Vintner.Services.Shell.DialogManager>();
        await Assert.IsType<ConfirmDialogViewModel>(Assert.Single(dialogs.Open).Content).ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("progress\n", await File.ReadAllTextAsync(slot));
        await AppFixture.WaitUntil(() => detail.Saves.Backups.Count == 2);
        Assert.Contains("恢复之前", detail.Saves.Backups.Select(b => b.TriggerText));
        AppFixture.Pump();
        window.GetVisualDescendants().OfType<Vintner.Views.Library.GameSavesView>().Single().GetVisualDescendants()
            .OfType<Button>().Last(b => b.IsEffectivelyVisible).BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-saves-backups-dark-zh");
    });

    [Fact]
    public Task Launch_button_shows_the_preparation_and_can_cancel_it() => Ui.Run(async () =>
    {
        var (app, window, library) = await StartAsync();
        using var _ = app;
        await app.AddScriptGameAsync("Proton Game");
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var item = library.Visible[0];

        // What GameActions does before a first Proton launch: a cancellable task the launch waits on.
        var queue = app.Services.GetRequiredService<Vintner.Core.Tasks.ITaskQueue>();
        var task = queue.Enqueue(new Vintner.Core.Tasks.BackgroundTaskRequest
        {
            Title = Vintner.Core.Localization.LocalizableText.Of("Task.Demo.Title"),
            Work = async ctx =>
            {
                ctx.ReportProgress(0.42, null);
                await Task.Delay(Timeout.Infinite, ctx.CancellationToken);
            },
        });
        item.Preparation = task;
        await AppFixture.WaitUntil(() => item.PreparationPercent > 40);
        Assert.True(item.IsPreparing);
        Assert.False(item.CanLaunch);

        item.ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => window.GetVisualDescendants().OfType<Vintner.Views.Library.LaunchButtonView>().Any());
        AppFixture.Pump();
        var launch = window.GetVisualDescendants().OfType<Vintner.Views.Library.LaunchButtonView>().Single();
        var texts = AppFixture.VisibleTexts(launch).ToList();
        Assert.Contains("正在准备…", texts);
        Assert.Contains("42%", texts);
        AppFixture.SaveScreenshot(window, "detail-preparing-dark-zh");

        item.CancelPreparationCommand.Execute(null);
        Assert.Equal(Vintner.Core.Tasks.BackgroundTaskState.Canceled, await task.Completion);
        item.Preparation = null;
        Assert.True(item.IsIdle);
    });

    [Fact]
    public Task Launching_a_native_game_records_a_session() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "End-to-end launch uses a shell script.");
        var (app, window, library) = await StartAsync();
        using var _ = app;
        await app.AddScriptGameAsync("Quick Game", "sleep 3");
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var item = library.Visible[0];

        await item.LaunchCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => item.IsRunning);
        AppFixture.SaveScreenshot(window, "library-running-dark-zh");

        // The launch button in the detail page turns into the running state with a stop button.
        item.ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => window.GetVisualDescendants().OfType<Vintner.Views.Library.LaunchButtonView>().Any());
        var launch = window.GetVisualDescendants().OfType<Vintner.Views.Library.LaunchButtonView>().Single();
        Assert.Contains("运行中", AppFixture.VisibleTexts(launch));
        Assert.DoesNotContain("开始游戏", AppFixture.VisibleTexts(launch));
        AppFixture.SaveScreenshot(window, "detail-running-dark-zh");
        await AppFixture.WaitUntil(() => item.IsIdle && item.Game.PlaytimeSeconds > 0, seconds: 30);

        var sessions = await app.Services.GetRequiredService<IPlaySessionRepository>().GetForGameAsync(item.Id);
        var session = Assert.Single(sessions);
        Assert.Equal(SessionState.Completed, session.State);
        Assert.InRange(session.DurationSeconds, 1, 10);
        Assert.NotNull(item.Game.LastPlayedAt);
    });

    [Fact]
    public Task Without_a_background_the_hero_uses_a_screenshot_or_the_cover() => Ui.Run(async () =>
    {
        var (app, window, library) = await StartAsync();
        using var _ = app;
        var games = app.Services.GetRequiredService<LibraryService>();
        Avalonia.Media.Color C(string hex) => Avalonia.Media.Color.Parse(hex);
        MediaRef Image(string name, int width, int height, string from, string to, bool? safe = true) =>
            new() { LocalPath = app.MakeImage(name, width, height, C(from), C(to)), IsSafe = safe, Width = width, Height = height, Source = "VNDB" };

        // VNDB gives screenshots but no background: the first safe, wide one stands in.
        var shots = await app.AddScriptGameAsync("Screenshot Novel");
        shots.Cover = Image("cover-a", 600, 900, "#1e3c72", "#2a5298");
        shots.Screenshots = [Image("shot-a1", 1280, 720, "#000000", "#434343", safe: false), Image("shot-a2", 1280, 720, "#f7971e", "#ffd200")];
        shots.Logo = Image("logo-a", 600, 200, "#ffffff", "#ffe0f0");
        await games.UpdateAsync(shots);

        // Only a cover (a local game, or a source without screenshots): the cover is the background.
        var cover = await app.AddScriptGameAsync("Cover Only Novel");
        cover.Cover = Image("cover-b", 600, 900, "#8e2de2", "#4a00e0");
        await games.UpdateAsync(cover);
        await AppFixture.WaitUntil(() => library.Visible.Count(v => v.HasCoverImage) == 2);

        library.Visible.Single(v => v.Title == "Screenshot Novel").ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.HasHeroImage == true);
        var detail = library.Detail!;
        Assert.EndsWith("shot-a2.png", HeroArtwork.For(detail.Item.Game)!.LocalPath, StringComparison.Ordinal);
        AppFixture.SaveScreenshot(window, "detail-hero-screenshot-dark-zh");

        // Labels and values stand on one line, digits and CJK alike.
        foreach (var fact in window.GetVisualDescendants().OfType<Vintner.Controls.BaselineRow>().Where(f => f.IsEffectivelyVisible))
        {
            var lines = fact.Children.OfType<TextBlock>().Select(t => t.Bounds.Y + t.TextLayout.Baseline).ToList();
            Assert.Equal(lines[0], lines[1], 0.51);
        }

        // A click shows it large; the arrow keys go through the others and Escape closes it.
        var previews = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("Preview")).ToList();
        Assert.Equal(2, previews.Count);
        previews[0].Command!.Execute(previews[0].CommandParameter);
        var dialogs = app.Services.GetRequiredService<Vintner.Services.Shell.DialogManager>();
        var viewer = Assert.IsType<Vintner.ViewModels.Dialogs.ImageViewerDialogViewModel>(Assert.Single(dialogs.Open).Content);
        await AppFixture.WaitUntil(() => !viewer.IsLoading);
        Assert.Equal(1280, viewer.Picture!.PixelSize.Width);
        Assert.Equal("第 1 张，共 2 张", viewer.PositionText);
        Assert.False(viewer.PreviousCommand.CanExecute(null));
        AppFixture.Pump();
        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.ArrowRight, Avalonia.Input.RawInputModifiers.None);
        await AppFixture.WaitUntil(() => viewer is { Index: 1, IsLoading: false });
        AppFixture.SaveDialogScreenshot(window, "detail-viewer-dark-zh");
        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
        AppFixture.Pump();
        Assert.Empty(dialogs.Open);
        detail.OpenScreenshotCommand.Execute(detail.Screenshots[0]);
        AppFixture.Pump();
        window.MouseDown(new Avalonia.Point(640, 400), Avalonia.Input.MouseButton.Left);
        window.MouseUp(new Avalonia.Point(640, 400), Avalonia.Input.MouseButton.Left);
        Assert.Empty(dialogs.Open);

        // Scrolled, the hero shrinks to a bar that stays, with the tabs under it, clear of the window buttons.
        var plate = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "WindowControlsPlate");
        var page = window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Page");
        var hero = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Hero");
        var tab = window.GetVisualDescendants().OfType<TabItem>().First();
        double Top(Avalonia.Visual v) => v.TranslatePoint(default, page)!.Value.Y;
        window.Height = 640;
        AppFixture.Pump();
        var full = hero.Bounds.Height;
        page.Offset = new Avalonia.Vector(0, 70);
        AppFixture.Pump();
        Assert.Equal(full - 70, hero.Bounds.Height, 1.0);
        page.Offset = new Avalonia.Vector(0, 5000);
        AppFixture.Pump();
        Assert.Equal(Vintner.Views.Library.GameDetailView.BarHeight, hero.Bounds.Height, 0.5);
        Assert.Equal(hero.Bounds.Height + 12, Top(tab), 1.0);
        Assert.DoesNotContain("Shown", plate.Classes);
        AppFixture.SaveScreenshot(window, "detail-scrolled-dark-zh");

        // The bar names the game in text, not with its logo.
        Assert.Contains("Screenshot Novel", AppFixture.VisibleTexts(hero));

        // With motion on, the hero sets out from the size it has and arrives at the new one.
        page.Offset = default;
        AppFixture.Pump();
        Vintner.Animation.MotionScope.SetForce(window, true);
        foreach (var (index, end) in new[] { (1, Vintner.Views.Library.GameDetailView.BarHeight), (0, full) })
        {
            var start = hero.Bounds.Height;
            detail.SelectedTabIndex = index;
            window.UpdateLayout();
            Assert.True(Math.Abs(hero.Bounds.Height - start) < Math.Abs(hero.Bounds.Height - end), $"jumped from {start} to {hero.Bounds.Height}");
            await AppFixture.WaitUntil(() => Math.Abs(hero.Bounds.Height - end) < 0.5);
        }

        Vintner.Animation.MotionScope.SetForce(window, false);
        page.Offset = new Avalonia.Vector(0, 5000);
        AppFixture.Pump();

        // Another tab keeps the bar; back on the overview the hero is whole again.
        detail.SelectedTabIndex = 1;
        AppFixture.Pump();
        Assert.Equal(Vintner.Views.Library.GameDetailView.BarHeight, hero.Bounds.Height, 0.5);
        detail.SelectedTabIndex = 0;
        AppFixture.Pump();
        Assert.Equal(0, page.Offset.Y);
        Assert.Equal(full, hero.Bounds.Height, 1.0);
        window.MouseWheel(hero.TranslatePoint(new Avalonia.Point(60, 40), window)!.Value, new Avalonia.Vector(0, -1));
        AppFixture.Pump();
        Assert.Equal(50, page.Offset.Y, 1.0);
        page.Offset = default;
        window.Height = 800;
        AppFixture.Pump();

        // A native game's options use the whole page.
        if (detail.Runtime is not null)
        {
            window.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 3;
            window.Width = 1600;
            window.Height = 1300;
            AppFixture.Pump();
            window.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.PlaceholderText == "%command%").Focus();
            AppFixture.Pump();
            AppFixture.SaveScreenshot(window, "detail-runtime-native-dark-zh");
            window.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 0;
            window.Width = 1280;
            window.Height = 800;
            AppFixture.Pump();
        }

        // A screenshot chosen from its menu becomes the background for good.
        await detail.UseAsHeroCommand.ExecuteAsync(detail.Screenshots[0]);
        var chosen = (await games.GetAsync(shots.Id))!;
        Assert.True(chosen.IsLocked(MetadataFields.Hero));
        Assert.Equal("VNDB", chosen.Hero!.Source);

        library.CloseDetailCommand.Execute(null);
        AppFixture.Pump();
        library.Visible.Single(v => v.Title == "Cover Only Novel").ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.HasHeroImage == true);
        Assert.DoesNotContain("CO", AppFixture.VisibleTexts(window));
        AppFixture.SaveScreenshot(window, "detail-hero-cover-dark-zh");
    });

    [Fact]
    public Task Covers_and_metadata_are_shown() => Ui.Run(async () =>
    {
        var (app, window, library) = await StartAsync();
        using var _ = app;
        var games = app.Services.GetRequiredService<LibraryService>();
        Avalonia.Media.Color C(string hex) => Avalonia.Media.Color.Parse(hex);

        var matched = await app.AddScriptGameAsync("Example Visual Novel");
        matched.Cover = new MediaRef { LocalPath = app.MakeImage("cover1", 600, 900, C("#3a1c71"), C("#d76d77")), Source = "Test" };
        matched.Hero = new MediaRef { LocalPath = app.MakeImage("hero1", 1920, 620, C("#0f2027"), C("#2c5364")), Source = "Test" };
        matched.OriginalTitle = "エグザンプル";
        matched.ReleaseDate = "2015-10-23";
        matched.Developers = ["Studio Example"];
        matched.Publishers = ["Publisher Example"];
        matched.Tags = ["Drama", "School", "Slice of Life"];
        matched.MetadataStatus = MetadataStatus.Matched;
        matched.LockedFields = [MetadataFields.Title];
        await games.UpdateAsync(matched);

        var adult = await app.AddScriptGameAsync("Adult Game");
        adult.Cover = new MediaRef { LocalPath = app.MakeImage("cover2", 600, 900, C("#ff512f"), C("#dd2476")), IsNsfw = true };
        await games.UpdateAsync(adult);

        var pending = await app.AddScriptGameAsync("Needs Confirmation");
        pending.MetadataStatus = MetadataStatus.Pending;
        await games.UpdateAsync(pending);

        await AppFixture.WaitUntil(() => library.Visible.Count == 3 && library.Visible.Count(v => v.HasCoverImage) == 2);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "library-covers-dark-zh");
        Assert.True(library.Visible.Single(v => v.Title == "Adult Game").IsCoverBlurred);
        Assert.True(library.Visible.Single(v => v.Title == "Needs Confirmation").IsPendingMatch);
        Assert.Contains("待确认", AppFixture.VisibleTexts(window));

        library.Visible.Single(v => v.Title == "Example Visual Novel").ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.HasHeroImage == true);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-metadata-dark-zh");
        Assert.Equal("Studio Example", library.Detail!.EditDevelopers);
        Assert.True(library.Detail.HasLockedFields);

        // The pencil turns the information into fields; editing a field locks it.
        Assert.False(library.Detail.IsEditingInfo);
        library.Detail.EditInfoCommand.Execute(null);
        AppFixture.Pump();
        Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), t => t.IsEffectivelyVisible && t.Text == "Studio Example");
        AppFixture.SaveScreenshot(window, "detail-edit-dark-zh");
        library.Detail.EditTags = "Drama, Romance";
        await library.Detail.SaveInfoCommand.ExecuteAsync(null);
        Assert.False(library.Detail.IsEditingInfo);
        var saved = await games.GetAsync(matched.Id);
        Assert.Equal(["Drama", "Romance"], saved!.Tags);
        Assert.True(saved.IsLocked(MetadataFields.Tags));
    });

    internal static byte[] MinimalPe()
    {
        var data = new byte[0x200];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(data, 0x3C);
        "PE\0\0"u8.ToArray().CopyTo(data, 0x80);
        BitConverter.GetBytes((ushort)0x8664).CopyTo(data, 0x84);
        BitConverter.GetBytes((ushort)0x20B).CopyTo(data, 0x80 + 24);
        BitConverter.GetBytes((ushort)2).CopyTo(data, 0x80 + 24 + 68);
        return data;
    }
}

internal static class VisualExtensions
{
    public static IEnumerable<T> GetVisualDescendantsOfType<T>(this Avalonia.Visual root) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<T>();
}

public sealed class StartupTests
{
    [Fact]
    public Task Startup_moves_github_token_into_the_credential_store() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Network = s.Network with { GitHubToken = "ghp_example" } });

        await Vintner.Bootstrap.AppHost.StartMetadataAsync(app.Services);

        var credentials = app.Services.GetRequiredService<ICredentialStore>();
        Assert.Equal("ghp_example", credentials.GetValue(CredentialNames.GitHubToken));
        Assert.Null(app.Settings.Current.Network.GitHubToken);
        Assert.DoesNotContain("ghp_example", await File.ReadAllTextAsync(app.Paths.SettingsPath));
    });
}
