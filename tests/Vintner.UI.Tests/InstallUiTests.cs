using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Installation;
using Vintner.Core.Library;
using Vintner.Core.Prefixes;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Services;
using Vintner.Tests.Common;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Pages;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>M5: fonts settings, installers, archives and Steam non-Steam games.</summary>
public sealed class InstallUiTests
{
    private static readonly string[] ArchiveEntries = ["サクラノ詩/サクラノ詩.exe", "サクラノ詩/data/背景.xp3", "サクラノ詩/説明書.txt"];

    private static async Task<(AppFixture App, MainWindow Window, MainWindowViewModel Main)> StartAsync(
        Action<IServiceCollection>? configure = null, Func<AppFixture, Task>? prepare = null)
    {
        var app = new AppFixture(configure);
        if (prepare is not null)
        {
            await prepare(app);
        }

        await app.ApplySettingsAsync(s => s with
        {
            Language = "zh-Hans",
            Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand },
            Install = s.Install with { GamesDirectory = Path.Combine(app.Root, "Games") },
        });
        app.InitializeAppearance();
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        return (app, window, main);
    }

    private static async Task WriteFontsAsync(AppFixture app)
    {
        Directory.CreateDirectory(app.SystemFontsDirectory);
        const string japanese = "あいアイ漢字";
        const string chinese = "汉这们字";
        await File.WriteAllBytesAsync(Path.Combine(app.SystemFontsDirectory, "NotoSansCJK-Regular.ttc"), FontBuilder.Collection(
            FontBuilder.Build(new Dictionary<ushort, string> { [0x409] = "Noto Sans CJK JP" }, japanese + chinese),
            FontBuilder.Build(new Dictionary<ushort, string> { [0x409] = "Noto Sans CJK SC" }, japanese + chinese)));
        await File.WriteAllBytesAsync(Path.Combine(app.SystemFontsDirectory, "NotoSerifCJK-Regular.ttc"), FontBuilder.Collection(
            FontBuilder.Build(new Dictionary<ushort, string> { [0x409] = "Noto Serif CJK JP" }, japanese + chinese)));
        await File.WriteAllBytesAsync(Path.Combine(app.SystemFontsDirectory, "DejaVuSans.ttf"),
            FontBuilder.Build(new Dictionary<ushort, string> { [0x409] = "DejaVu Sans" }, "abc"));
    }

    [Fact]
    public Task Settings_pick_cjk_fonts_from_the_system() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefix fonts exist only on Linux.");
        var (app, window, main) = await StartAsync(prepare: WriteFontsAsync);
        using var _ = app;
        var page = app.Services.GetRequiredService<SettingsPageViewModel>();
        main.ActivePage = page;
        await AppFixture.WaitUntil(() => page.JapaneseSansOptions.Count > 1 && page.SelectedJapaneseSans is not null);
        page.ShowCategory("fonts");
        AppFixture.Pump();

        var title = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "字体与 Galgame");
        var scroll = title.FindAncestorOfType<ScrollViewer>()!;
        var top = title.TranslatePoint(default, (Visual)scroll.Content!)!.Value.Y;
        scroll.Offset = new Vector(0, top - 40);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-fonts-dark-zh");

        Assert.True(page.HasFonts);
        Assert.Contains(AppFixture.VisibleTexts(window), s => s.StartsWith("可用 CJK 字体", StringComparison.Ordinal));
        Assert.Equal("可用 CJK 字体 2 个（导入 0 个）", page.FontSummary);
        Assert.DoesNotContain(page.JapaneseSansOptions, o => o.Choice?.Family == "DejaVu Sans");
        Assert.Equal("自动（Noto Sans CJK JP）", page.SelectedJapaneseSans!.Label);
        Assert.Equal("自动（Noto Serif CJK JP）", page.SelectedJapaneseSerif!.Label);

        page.SelectedChinese = page.ChineseOptions.First(o => o.Choice?.Family == "Noto Sans CJK SC");
        await AppFixture.WaitUntil(() => app.Settings.Current.Fonts.Chinese?.Family == "Noto Sans CJK SC");
    });

    [Fact]
    public Task Prefix_and_runner_folders_can_be_chosen_and_moved() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes exist only on Linux.");
        var (app, window, main) = await StartAsync(prepare: async a =>
        {
            a.AddFakeRunners();
            a.Services.GetRequiredService<Vintner.Core.Runners.RunnerService>().Refresh();
            var game = await a.AddScriptGameAsync("千恋万花", translated: true);
            await a.Services.GetRequiredService<PrefixService>().EnsureForGameAsync(game);
        });
        using var _ = app;
        var page = app.Services.GetRequiredService<SettingsPageViewModel>();
        main.ActivePage = page;
        page.ShowCategory("install");
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "settings-folders-dark-zh");
        Assert.Equal(0, page.PrefixesElsewhere);

        var folder = Path.Combine(app.Root, "大硬盘", "prefixes");
        await page.UseStorageAsync(Vintner.Core.Storage.StorageKind.Prefixes, folder);
        AppFixture.Pump();
        AppFixture.SaveDialogScreenshot(window, "dialog-move-prefixes-dark-zh");
        var ask = window.GetVisualDescendants().OfType<Vintner.Views.Dialogs.ConfirmDialogView>().Single();
        Assert.Contains("留在原处", AppFixture.VisibleTexts(ask));

        // Left where it is: the page says so and can still move it.
        ((ConfirmDialogViewModel)ask.DataContext!).CancelCommand.Execute(null);
        await AppFixture.WaitUntil(() => !window.GetVisualDescendants().OfType<Vintner.Views.Dialogs.ConfirmDialogView>().Any());
        Assert.Contains(folder, AppFixture.VisibleTexts(window));
        Assert.Contains("仍在原来的目录中：1 个", AppFixture.VisibleTexts(window));
        AppFixture.SaveScreenshot(window, "settings-folders-elsewhere-dark-zh");

        await page.MoveStorageCommand.ExecuteAsync(Vintner.Core.Storage.StorageKind.Prefixes);
        await AppFixture.WaitUntil(() => page.PrefixesElsewhere == 0);
        Assert.All(await app.Services.GetRequiredService<PrefixService>().GetAllAsync(), p => Assert.StartsWith(folder, p.Path, StringComparison.Ordinal));
    });

    [Fact]
    public Task Archive_with_shift_jis_names_is_extracted_into_the_games_folder() => Ui.Run(async () =>
    {
        var (app, window, _) = await StartAsync();
        using var __ = app;
        var archive = Path.Combine(app.Root, "downloads", "sakura.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
        await using (var stream = File.Create(archive))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false, FileNameEncoding.Get(FileNameEncoding.ShiftJis)))
        {
            foreach (var name in ArchiveEntries)
            {
                await using var entry = await zip.CreateEntry(name).OpenAsync();
                await entry.WriteAsync(name == "サクラノ詩/サクラノ詩.exe" ? LibraryTests.MinimalPe() : "data"u8.ToArray());
            }
        }

        var flow = app.Services.GetRequiredService<InstallFlow>();
        Assert.True(flow.IsArchive(archive));
        var extracted = new TaskCompletionSource<string>();
        ArchiveDialogViewModel? dialog = null;
        app.Services.GetRequiredService<UiShell>().ShowDialog(d => dialog = new ArchiveDialogViewModel(d, flow, archive, path =>
        {
            extracted.TrySetResult(path);
            return Task.CompletedTask;
        }));
        await AppFixture.WaitUntil(() => dialog?.IsReady == true);
        AppFixture.Pump();

        // No screenshot: the dialog backdrop blur renders as solid black in headless mode.
        Assert.Equal(FileNameEncoding.ShiftJis, dialog!.SelectedEncoding!.Candidate.Name);
        Assert.Contains("サクラノ詩/説明書.txt", dialog.Sample);
        Assert.Equal(Path.Combine(app.Root, "Games", "サクラノ詩"), dialog.GameDirectory);
        var texts = AppFixture.VisibleTexts(window).ToList();
        Assert.Contains("从压缩包导入", texts);
        Assert.Contains("文件名编码", texts);

        dialog.ExtractCommand.Execute(null);
        var directory = await extracted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(app.Root, "Games", "サクラノ詩"), directory);
        Assert.True(File.Exists(Path.Combine(directory, "data", "背景.xp3")));
        Assert.True(File.Exists(archive));
    });

    [Fact]
    public Task Installer_dialog_finds_the_installed_game() => Ui.Run(async () =>
    {
        var host = new FakeInstallerHost();
        var (app, window, _) = await StartAsync(services => services.AddSingleton<IInstallerHost>(host));
        using var __ = app;
        host.Root = Path.Combine(app.Root, "install-root");
        var setup = Path.Combine(app.Root, "downloads", "Great Game", "setup.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(setup)!);
        await File.WriteAllBytesAsync(setup, LibraryTests.MinimalPe());

        var flow = app.Services.GetRequiredService<InstallFlow>();
        Vintner.Core.Games.Game? added = null;
        flow.GameAdded += (_, game) => added = game;
        InstallDialogViewModel? dialog = null;
        app.Services.GetRequiredService<UiShell>().ShowDialog(d => dialog = new InstallDialogViewModel(d, flow, setup));
        AppFixture.Pump();
        Assert.Equal("Great Game", dialog!.Title);
        Assert.Equal(PrefixTemplate.DefaultId, dialog.SelectedTemplate.Value);
        Assert.Contains("安装游戏", AppFixture.VisibleTexts(window));
        Assert.Contains("运行安装程序", AppFixture.VisibleTexts(window));

        await dialog.StartCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => dialog.IsResults);
        AppFixture.Pump();
        Assert.Equal(setup, host.Ran);
        var best = dialog.SelectedCandidate!;
        Assert.EndsWith("GreatGame.exe", best.Path, StringComparison.Ordinal);
        Assert.Equal("新文件夹", best.SourceText);
        Assert.Contains("请选择游戏的主程序：", AppFixture.VisibleTexts(window));

        await dialog.AddCommand.ExecuteAsync(null);
        Assert.NotNull(added);
        Assert.Equal("Great Game", added!.Title);
        var stored = await app.Services.GetRequiredService<LibraryService>().GetAsync(added.Id);
        Assert.Equal(Path.GetDirectoryName(best.Path), stored!.InstallDirectory);
        Assert.Equal("GreatGame.exe", Path.GetFileName(stored.DefaultProfile!.Executable));
    });

    [Fact]
    public Task Disc_images_offer_their_installers_or_the_game_itself() => Ui.Run(async () =>
    {
        var host = new FakeInstallerHost();
        var (app, window, _) = await StartAsync(services => services.AddSingleton<IInstallerHost>(host));
        using var __ = app;
        host.Root = Path.Combine(app.Root, "install-root");
        var dialogs = app.Services.GetRequiredService<Vintner.Services.Shell.DialogManager>();
        var library = app.Services.GetRequiredService<Vintner.ViewModels.Library.LibraryPageViewModel>();
        var image = Path.Combine(app.Root, "サクラノ詩.iso");
        BuildDisc(image, "SAKURA", ("autorun.inf", "[autorun]\r\nopen=menu.exe\r\n"u8.ToArray()), ("menu.exe", LibraryTests.MinimalPe()), ("setup.exe", LibraryTests.MinimalPe()));

        await library.AddFromPathAsync(image);
        AppFixture.Pump();
        var dialog = Assert.IsType<InstallDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.Equal("サクラノ詩", dialog.Title);
        Assert.Equal(["setup.exe", "menu.exe"], dialog.Programs);
        Assert.Contains("光盘里的安装程序", AppFixture.VisibleTexts(window));
        dialog.SelectedProgram = "menu.exe";
        await dialog.StartCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => dialog.IsResults);
        Assert.Equal("menu.exe", Path.GetFileName(host.Ran));
        dialog.CancelCommand.Execute(null);
        await AppFixture.WaitUntil(() => dialogs.Open.Count == 0);

        // No installer: the disc holds the game.
        var plain = Path.Combine(app.Root, "Plain Game.iso");
        BuildDisc(plain, "PLAIN", ("game.exe", LibraryTests.MinimalPe()));
        await library.AddFromPathAsync(plain);
        var copy = Assert.IsType<ArchiveDialogViewModel>(Assert.Single(dialogs.Open).Content);
        await AppFixture.WaitUntil(() => copy.IsReady);
        Assert.Equal(Path.Combine(app.Root, "Games", "Plain Game"), copy.GameDirectory);
    });

    private static void BuildDisc(string path, string label, params (string Path, byte[] Content)[] files)
    {
        var builder = new DiscUtils.Iso9660.CDBuilder { UseJoliet = true, VolumeIdentifier = label };
        foreach (var (name, content) in files)
        {
            builder.AddFile(name, content);
        }

        builder.Build(path);
    }

    private static async Task WriteShortcutsAsync(AppFixture app)
    {
        var steam = new FakeSteam(Path.Combine(app.Root, "steam"));
        steam.AddAccount(42, "Player");
        var games = Path.Combine(app.Root, "MyGames", "Tool");
        Directory.CreateDirectory(games);
        var exe = Path.Combine(games, "tool.exe");
        await File.WriteAllBytesAsync(exe, LibraryTests.MinimalPe());
        steam.WriteShortcuts(42,
            (-1332714938, "My Tool", $"\"{exe}\"", $"\"{games}\"", "%command% --fast"),
            (12345, "Gone", "\"/nowhere/gone.exe\"", "\"/nowhere\"", string.Empty));
    }

    [Fact]
    public Task Steam_non_steam_games_are_imported() => Ui.Run(async () =>
    {
        var (app, window, main) = await StartAsync(prepare: WriteShortcutsAsync);
        using var _ = app;
        var page = app.Services.GetRequiredService<SteamPageViewModel>();
        main.ActivePage = page;
        page.Section = 1;
        await AppFixture.WaitUntil(() => page.Shortcuts.Count == 2);
        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Contains("My Tool"));
        AppFixture.SaveScreenshot(window, "steam-shortcuts-dark-zh");
        Assert.Contains("文件不存在", AppFixture.VisibleTexts(window));
        Assert.False(page.Shortcuts.Single(s => s.Name == "Gone").CanSelect);

        page.Shortcuts.Single(s => s.Name == "My Tool").IsSelected = true;
        await page.ImportShortcutsCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => page.Shortcuts.Single(s => s.Name == "My Tool").IsImported);

        var game = (await app.Services.GetRequiredService<LibraryService>().GetAllAsync()).Single();
        Assert.Equal("My Tool", game.Title);
        Assert.Equal("%command% --fast", game.DefaultProfile!.Settings.CommandTemplate);
    });

    /// <summary>"Installs" Great Game into Program Files of a fake prefix.</summary>
    private sealed class FakeInstallerHost : IInstallerHost
    {
        public string Root { get; set; } = string.Empty;

        public string? Ran { get; private set; }

        private string PrefixPath(Prefix? prefix) => prefix?.Path ?? Root;

        public IInstallEnvironment CreateEnvironment(Prefix? prefix)
        {
            Directory.CreateDirectory(Path.Combine(PrefixPath(prefix), "drive_c", "Program Files"));
            return new PrefixInstallEnvironment(PrefixPath(prefix));
        }

        public Task PrepareAsync(Prefix? prefix, ITaskContext context) => Task.CompletedTask;

        public async Task<int?> RunAsync(Prefix? prefix, string installer, ITaskContext context)
        {
            Ran = installer;
            var dir = Path.Combine(PrefixPath(prefix), "drive_c", "Program Files", "Great Game");
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(Path.Combine(dir, "GreatGame.exe"), LibraryTests.MinimalPe(), context.CancellationToken);
            return 0;
        }
    }
}
