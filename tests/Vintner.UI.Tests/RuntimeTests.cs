using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Net;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.Services.Shell;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Runtime;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Runtime page, the game runtime tab and launching through a runner (Linux only).</summary>
public sealed class RuntimeTests
{
    /// <summary>Proton-Anime has two releases; every other repository none (no network in tests).</summary>
    private sealed class FakeReleases : IReleaseClient
    {
        public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(string repository, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReleaseInfo>>(repository switch
            {
                "GloriousEggroll/proton-ge-custom" => [Release("GE-Proton11-19", DateTimeOffset.UtcNow.AddDays(-2))],
                "MrLGamer/proton-anime" =>
                [
                    Release("Anime-Proton11-8", DateTimeOffset.UtcNow.AddDays(-8)),
                    Release("Anime-Proton11-7", DateTimeOffset.UtcNow.AddDays(-29)),
                ],
                _ => [],
            });

        private static ReleaseInfo Release(string tag, DateTimeOffset published) => new()
        {
            Tag = tag,
            PublishedAt = published,
            Assets =
            [
                new ReleaseAsset($"{tag}.tar.gz", new Uri($"https://example.invalid/{tag}.tar.gz"), 570L << 20),
                new ReleaseAsset($"{tag}.sha512sum", new Uri($"https://example.invalid/{tag}.sha512sum"), 1),
            ],
        };
    }

    private static async Task<(AppFixture App, MainWindow Window, MainWindowViewModel Main)> StartAsync(string language = "zh-Hans")
    {
        var app = new AppFixture(services => services.AddSingleton<IReleaseClient>(new FakeReleases()));
        app.AddFakeRunners();
        await app.ApplySettingsAsync(s => s with { Language = language, Appearance = s.Appearance with { Theme = ThemeMode.Dark, Accent = AccentMode.Brand } });
        app.InitializeAppearance();
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        AppFixture.Pump();
        return (app, window, main);
    }

    [Fact]
    public Task Launch_options_say_what_overrides_them_and_have_dll_overrides() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Launch options are Linux-only.");
        var (app, window, _) = await StartAsync();
        using var _ = app;
        await app.ApplySettingsAsync(s => s with { Launch = s.Launch with { CommandTemplate = "gamemoderun %command%" } });
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        var games = app.Services.GetRequiredService<LibraryService>();
        var game = await app.AddScriptGameAsync("素晴らしき日々", translated: true);
        await File.WriteAllTextAsync(Path.Combine(game.InstallDirectory, "VERSION.dll"), "MZ", TestContext.Current.CancellationToken);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        library.Visible[0].ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.Runtime?.LaunchOptions.AutomaticDlls is not null);
        var detail = library.Detail!;
        var runtime = detail.Runtime!;
        var options = runtime.LaunchOptions;

        // The options for all games apply until the game has its own.
        Assert.Equal("留空时使用全局启动选项：gamemoderun %command%", runtime.GlobalOptionsText);
        Assert.Equal("留空时使用全局启动选项：gamemoderun %command%", detail.SelectedProfile!.InheritedText);
        Assert.Contains("version.dll", options.AutomaticDlls, StringComparison.Ordinal);

        // Rows write the line; an unfinished one stays as typed.
        options.AddDllCommand.Execute(null);
        Assert.Equal(string.Empty, options.Text);
        options.Dlls[0].Name = "winmm.dll";
        options.AddDllCommand.Execute(null);
        options.Dlls[1].Name = "d3d9";
        options.Dlls[1].SelectedMode = options.Dlls[1].Modes.Single(m => (DllOverrideMode)m.Value == DllOverrideMode.BuiltinOnly);
        options.AddDllCommand.Execute(null);
        options.Dlls[2].Name = "a b";
        Assert.True(options.Dlls[2].IsInvalid);
        Assert.Equal(["winmm.dll", "d3d9", "a b"], options.Dlls.Select(d => d.Name));
        Assert.Equal([new("winmm", DllOverrideMode.NativeFirst), new("d3d9", DllOverrideMode.BuiltinOnly)], Overrides());
        Assert.StartsWith("这个游戏不使用全局启动选项", runtime.GlobalOptionsText, StringComparison.Ordinal);

        // The line writes the rows.
        options.Text = "WINEDLLOVERRIDES=dsound=n,b DXVK_HUD=fps %command%";
        Assert.Equal("dsound", Assert.Single(options.Dlls).Name);
        options.Dlls[0].RemoveCommand.Execute(null);
        Assert.Equal("DXVK_HUD=fps %command%", options.Text);
        options.AddDllCommand.Execute(null);
        options.Dlls[0].Name = "winmm";
        await runtime.SaveWrappersCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => detail.SelectedProfile!.InheritedText!.StartsWith("留空时使用“运行环境”页的启动选项", StringComparison.Ordinal));

        // A launch item with options of its own: both places say so.
        Assert.Null(runtime.OverriddenText);
        detail.SelectedProfile!.CommandTemplate = "mangohud %command%";
        Assert.True(detail.SelectedProfile.ReplacesInherited);
        await detail.SaveProfilesCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => runtime.OverriddenText is not null);
        detail.SelectedTabIndex = GameDetailViewModel.LaunchSettingsTabIndex;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-launch-settings-replaces-dark-zh");

        detail.SelectedTabIndex = GameDetailViewModel.RuntimeTabIndex;
        AppFixture.Pump();
        window.GetVisualDescendantsOfType<TextBlock>().Single(t => t.Text == runtime.OverriddenText).BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-launch-options-overridden-dark-zh");
        window.GetVisualDescendantsOfType<TextBlock>().Single(t => t.Text == options.AutomaticDlls).BringIntoView();
        window.GetVisualDescendantsOfType<Button>().Single(b => ReferenceEquals(b.Command, options.AddDllCommand)).BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-dll-overrides-dark-zh");
        runtime.ShowLaunchSettingsCommand.Execute(null);
        Assert.Equal(GameDetailViewModel.LaunchSettingsTabIndex, detail.SelectedTabIndex);

        IReadOnlyList<DllOverride> Overrides() => DllOverrides.Parse(LaunchOptionsLine.Parse(options.Text).GetEnvironment(GameDlls.Variable));
    });

    [Fact]
    public Task Runtime_page_lists_runners_prefixes_and_tools() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, window, main) = await StartAsync();
        using var _ = app;
        var game = await app.AddScriptGameAsync("サクラノ詩", translated: true);
        await app.Services.GetRequiredService<PrefixService>().EnsureForGameAsync(game);
        await app.Services.GetRequiredService<PrefixService>().CreateSharedAsync("Galgames", RunnerRef.Latest("GE-Proton"));

        var runtime = app.Services.GetRequiredService<RuntimePageViewModel>();
        main.ActivePage = runtime;
        await AppFixture.WaitUntil(() => runtime.Installed.Count == 3 && runtime.Prefixes.Count == 2);
        AppFixture.SaveScreenshot(window, "runtime-runners-dark-zh");
        Assert.Equal(["DXVK 3.2", "VKD3D-Proton 3.2"], runtime.Components.Select(c => c.Name));
        Assert.Contains("图形组件", AppFixture.VisibleTexts(window));

        Assert.Equal(
            ["proton:managed:GE-Proton11-16", "proton:steam:Proton 9.0 (Beta)", "wine:managed:wine-11.23-staging-amd64"],
            runtime.Installed.Select(r => r.Runner.Id));
        Assert.Contains("自动（GE-Proton11-16）", runtime.DefaultChoices.Select(c => c.Label));

        // Components are offered as download sources, without a variant picker.
        runtime.SelectedSource = runtime.Sources.Single(s => s.Label == "DXVK (组件)");
        Assert.False(runtime.HasVariantChoice);

        // Proton forks from ProtonPlus' list, each with a description and its repository.
        Assert.Equal(
            ["GE-Proton", "Proton-CachyOS", "DW-Proton", "Proton-Wineland", "Proton-EM", "Proton-RTSP", "Proton-Anime", "WE-Proton", "Proton-HEVC"],
            runtime.Sources.Select(s => (RunnerSource)s.Value!).Where(s => s.Type == RunnerType.Proton).Select(s => s.Family));
        runtime.SelectedSource = runtime.Sources.Single(s => s.Label == "Proton-Anime (Proton)");
        runtime.SelectedTab = RuntimePageViewModel.DownloadsTab;
        await AppFixture.WaitUntil(() => runtime.Releases.Count == 2);
        AppFixture.SaveScreenshot(window, "runtime-downloads-dark-zh");
        Assert.Equal("github.com/MrLGamer/proton-anime", runtime.SourceRepository);
        Assert.Contains("GE-Proton 分支，修复了二次元抽卡游戏及其启动器的问题。", AppFixture.VisibleTexts(window));
        Assert.Equal(["Anime-Proton11-8", "Anime-Proton11-7"], runtime.Releases.Select(r => r.Release.Tag));

        runtime.SelectedTab = 2;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "runtime-prefixes-dark-zh");
        Assert.Contains("Galgames", AppFixture.VisibleTexts(window));

        runtime.SelectedTab = 4;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "runtime-tools-dark-zh");
        Assert.Contains("umu-run", AppFixture.VisibleTexts(window));
    });

    [Fact]
    public Task Updates_are_announced_listed_and_old_versions_cleaned_up() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, window, main) = await StartAsync();
        using var _ = app;
        var runtime = app.Services.GetRequiredService<RuntimePageViewModel>();
        var toasts = app.Services.GetRequiredService<ToastManager>();
        var dialogs = app.Services.GetRequiredService<DialogManager>();

        // The daily check runs in the background and shows a toast that leads to the page.
        await app.Services.GetRequiredService<RunnerUpdateService>().CheckAsync();
        await AppFixture.WaitUntil(() => toasts.Toasts.Count == 1);
        var toast = toasts.Toasts[0];
        Assert.Equal("运行器有新版本", toast.Title);
        Assert.Equal("GE-Proton11-19", toast.Detail);
        toast.PrimaryAction!.Run();
        Assert.Same(runtime, main.ActivePage);
        AppFixture.Pump();
        Assert.Equal("GE-Proton，已安装 GE-Proton11-16", Assert.Single(runtime.Updates).Detail);
        AppFixture.SaveScreenshot(window, "runtime-updates-dark-zh");

        // The new build next to the old one: the notice goes, the old one can be cleaned up.
        var root = app.Services.GetRequiredService<RunnerService>().Paths.ManagedRoot;
        var fresh = Path.Combine(root, "proton", "GE-Proton11-19");
        Directory.CreateDirectory(fresh);
        await File.WriteAllTextAsync(Path.Combine(fresh, "proton"), string.Empty);
        await File.WriteAllTextAsync(Path.Combine(fresh, RunnerDiscovery.InstalledMarker), string.Empty);
        app.Services.GetRequiredService<RunnerService>().Refresh();
        await AppFixture.WaitUntil(() => !runtime.HasUpdates);
        await runtime.CleanUpCommand.ExecuteAsync(null);
        AppFixture.Pump();
        var dialog = Assert.IsType<CleanUpDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.Equal("GE-Proton11-16", Assert.Single(dialog.Builds).Name);
        AppFixture.SaveScreenshot(window, "runtime-clean-up-dark-zh");
        await dialog.DeleteCommand.ExecuteAsync(null);
        Assert.False(Directory.Exists(Path.Combine(root, "proton", "GE-Proton11-16")));
    });

    [Fact]
    public Task Templates_of_your_own_are_created_copied_saved_from_a_game_and_deleted() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes are Linux-only.");
        var (app, window, main) = await StartAsync();
        using var _ = app;
        var templates = app.Services.GetRequiredService<PrefixTemplateService>();
        var dialogs = app.Services.GetRequiredService<DialogManager>();
        var runtime = app.Services.GetRequiredService<RuntimePageViewModel>();
        main.ActivePage = runtime;
        runtime.SelectedTab = RuntimePageViewModel.TemplatesTab;
        AppFixture.Pump();
        Assert.Contains("还没有自己的模板", AppFixture.VisibleTexts(window));
        Assert.Equal(["默认", "Galgame（日文）", "Galgame（中文汉化版）", "老游戏"], runtime.BuiltInTemplates.Select(t => t.Name));
        Assert.Contains("区域 ja_JP.UTF-8、日文字体替换", runtime.BuiltInTemplates.Select(t => t.Summary));

        // A new one: a line without "=" in the environment cannot be saved.
        runtime.NewTemplateCommand.Execute(null);
        AppFixture.Pump();
        var editor = Assert.IsType<TemplateEditorDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.Equal("请给模板起个名字。", editor.Problem);
        editor.Name = "老日文游戏";
        editor.SelectedLocale = editor.LocaleOptions.Single(o => (string)o.Value == "ja_JP.UTF-8");
        editor.SelectedFonts = editor.FontOptions.Single(o => (FontReplacementSet)o.Value == FontReplacementSet.Japanese);
        editor.VerbsText = "quartz  vcrun2008";
        editor.EnvironmentText = "WINEDLLOVERRIDES";
        Assert.False(editor.SaveCommand.CanExecute(null));
        Assert.Equal("每行环境变量都需要写成“名称=值”。", editor.Problem);
        editor.EnvironmentText = "# DLL\nWINEDLLOVERRIDES=d3dx9_43=n,b\n";
        Assert.True(editor.SaveCommand.CanExecute(null));
        AppFixture.SaveScreenshot(window, "runtime-template-editor-dark-zh");
        await editor.SaveCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => runtime.UserTemplates.Count == 1);
        var saved = Assert.Single(templates.User);
        Assert.Equal(["quartz", "vcrun2008"], saved.Verbs);
        Assert.Equal("d3dx9_43=n,b", saved.Environment!["WINEDLLOVERRIDES"]);
        Assert.Equal("区域 ja_JP.UTF-8、日文字体替换、依赖 quartz vcrun2008、环境变量 WINEDLLOVERRIDES", runtime.UserTemplates[0].Summary);
        AppFixture.SaveScreenshot(window, "runtime-templates-dark-zh");

        // A built-in one is copied, not changed.
        runtime.CopyTemplate(runtime.BuiltInTemplates.Single(t => t.Template.Id == PrefixTemplate.LegacyId));
        AppFixture.Pump();
        editor = Assert.IsType<TemplateEditorDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.Equal("老游戏（副本）", editor.Name);
        await editor.SaveCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => runtime.UserTemplates.Count == 2);
        Assert.Equal(["d3dx9", "vcrun2008"], templates.User[1].Verbs);

        // The game's runtime tab offers them, and keeps its prefix's setup as a new one.
        var game = await app.AddScriptGameAsync("サクラノ詩", translated: true);
        var prefixes = app.Services.GetRequiredService<PrefixService>();
        var prefix = await prefixes.EnsureForGameAsync(game);
        prefix.Settings = prefix.Settings with { Locale = "zh_CN.UTF-8", Environment = new() { ["DXVK_HUD"] = "fps" } };
        await app.Services.GetRequiredService<IPrefixRepository>().UpdateAsync(prefix, TestContext.Current.CancellationToken);
        var gameRuntime = ActivatorUtilities.CreateInstance<GameRuntimeViewModel>(app.Services, game);
        await AppFixture.WaitUntil(() => gameRuntime.Prefix is not null);
        Assert.Contains("老日文游戏", gameRuntime.Templates.Select(t => t.Label));
        gameRuntime.SaveAsTemplateCommand.Execute(null);
        AppFixture.Pump();
        var naming = Assert.IsType<SaveTemplateDialogViewModel>(Assert.Single(dialogs.Open).Content);
        Assert.Equal("サクラノ詩", naming.Name);
        Assert.Equal("区域 zh_CN.UTF-8、环境变量 DXVK_HUD", naming.Summary);
        await naming.SaveCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => gameRuntime.Templates.Any(t => t.Label == "サクラノ詩"));
        gameRuntime.Detach();

        // Chosen for visual novels in the settings; deleting it goes back to the automatic choice.
        await app.ApplySettingsAsync(s => s with { Fonts = s.Fonts with { GalgameTemplateId = saved.Id } });
        Assert.Equal(saved.Id, templates.ForVisualNovel(game).Id);
        runtime.ConfirmDeleteTemplate(runtime.UserTemplates.Single(t => t.Template.Id == saved.Id));
        AppFixture.Pump();
        var confirm = Assert.IsType<ConfirmDialogViewModel>(Assert.Single(dialogs.Open).Content);
        await confirm.ConfirmCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => runtime.UserTemplates.Count == 2);
        Assert.Null(app.Settings.Current.Fonts.GalgameTemplateId);
        Assert.Equal(PrefixTemplate.GalgameJapaneseId, templates.ForVisualNovel(game).Id);
    });

    [Fact]
    public Task Game_runtime_tab_selects_prefix_runner_and_wrappers() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, window, main) = await StartAsync("en");
        using var _ = app;
        await app.AddScriptGameAsync("Windows Game", translated: true);
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);

        library.Visible[0].ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.Runtime?.Prefix is not null);
        var runtime = library.Detail!.Runtime!;
        AppFixture.Pump();
        window.GetVisualDescendantsOfType<TabControl>().First().SelectedIndex = 3;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-runtime-dark-en");

        Assert.Equal("Dedicated prefix (this game only)", runtime.SelectedPrefixChoice!.Label);
        Assert.StartsWith("Global default (GE-Proton11-16)", runtime.SelectedRunner!.Label, StringComparison.Ordinal);
        Assert.False(runtime.IsWinePrefix);
        Assert.Empty(runtime.Components);
        Assert.Contains("This prefix uses Proton, which already includes DXVK and VKD3D-Proton.", AppFixture.VisibleTexts(window));

        // Pick Wine and turn on GameMode + Japanese locale.
        runtime.SelectedRunner = runtime.RunnerOptions.Single(o => (string)o.Value == "exact:wine:managed:wine-11.23-staging-amd64");
        runtime.SelectedLocale = runtime.LocaleOptions.Single(o => (string)o.Value == "ja_JP.UTF-8");
        runtime.LaunchOptions.Item("gamemode").IsOn = true;
        Assert.Equal("gamemoderun %command%", runtime.LaunchOptions.Text);
        await runtime.SaveWrappersCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => runtime.Prefix?.RunnerRef == "exact:wine:managed:wine-11.23-staging-amd64");

        var game = await app.Services.GetRequiredService<LibraryService>().GetAsync(library.Visible[0].Id);
        Assert.Equal("ja_JP.UTF-8", game!.Settings.Locale);
        Assert.Equal("gamemoderun %command%", game.Settings.CommandTemplate);
        var prefix = await app.Services.GetRequiredService<PrefixService>().GetAsync(game.PrefixId!.Value);
        Assert.Equal(RunnerType.Wine, prefix!.RunnerType);

        // Automatic handling can be switched off: the locale and the game's own fonts.
        Assert.Null(runtime.AutomaticLocaleText);
        Assert.False(runtime.HasGameFonts);
        await File.WriteAllBytesAsync(Path.Combine(game.InstallDirectory, "font.ttf"), [1, 2, 3], TestContext.Current.CancellationToken);
        runtime.SelectedLocale = runtime.LocaleOptions[0];
        Assert.NotNull(runtime.AutomaticLocaleText);
        runtime.SelectedLocale = runtime.LocaleOptions.Single(o => (string)o.Value == LaunchSettings.NoLocale);
        Assert.Null(runtime.AutomaticLocaleText);
        runtime.InstallGameFonts = false;
        Assert.True(runtime.CanSave);
        await runtime.SaveWrappersCommand.ExecuteAsync(null);
        Assert.False(runtime.IsDirty);
        game = await app.Services.GetRequiredService<LibraryService>().GetAsync(game.Id);
        Assert.Equal(LaunchSettings.NoLocale, game!.Settings.Locale);
        Assert.False(game.Settings.GameFonts);

        // A Wine prefix offers the downloaded components.
        await AppFixture.WaitUntil(() => runtime.IsWinePrefix && runtime.Components.Count == 3);
        var dxvk = runtime.Components[0];
        Assert.Equal("DXVK", dxvk.Name);
        Assert.Equal(["Off (Wine built-in)", "3.2"], dxvk.Options.Select(o => o.Label));
        Assert.Equal(["Off (Wine built-in)"], runtime.Components[2].Options.Select(o => o.Label));

        // Wine: no Proton options, DXVK's still apply.
        Assert.False(runtime.LaunchOptions.Item("proton-wayland").IsVisible);
        Assert.True(runtime.LaunchOptions.Item("dxvk-fps").IsVisible);
        window.GetVisualDescendantsOfType<ScrollViewer>().First(s => s.Extent.Height > s.Viewport.Height).Offset = new Avalonia.Vector(0, 380);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-runtime-wine-dark-en");
        Assert.Contains("Direct3D 8–11 on Vulkan", AppFixture.VisibleTexts(window));
    });

    [Fact]
    public Task Picking_wine_for_a_proton_prefix_offers_another_prefix() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, window, _) = await StartAsync();
        using var _ = app;
        var wine = Directory.GetFiles(Path.Combine(app.Root, "data", "runners", "wine"), "wine", SearchOption.AllDirectories).Single();
        await File.WriteAllTextAsync(wine, "#!/bin/sh\nmkdir -p \"$WINEPREFIX/drive_c/users\"\n");
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(wine, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var game = await app.AddScriptGameAsync("Windows Game", translated: true);
        var prefixes = app.Services.GetRequiredService<PrefixService>();
        var proton = await prefixes.EnsureForGameAsync(game);
        Directory.CreateDirectory(Path.Combine(proton.Path, "drive_c"));
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        library.Visible[0].ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.Runtime?.Prefix is not null);
        var runtime = library.Detail!.Runtime!;
        AppFixture.Pump();
        window.GetVisualDescendantsOfType<TabControl>().First().SelectedIndex = 3;
        AppFixture.Pump();

        const string Wine = "exact:wine:managed:wine-11.23-staging-amd64";
        var before = runtime.SelectedRunner!.Value;
        runtime.SelectedRunner = runtime.RunnerOptions.Single(o => (string)o.Value == Wine);
        var dialogs = app.Services.GetRequiredService<DialogManager>();
        await AppFixture.WaitUntil(() => dialogs.Open.Count == 1);
        AppFixture.Pump();
        AppFixture.SaveDialogScreenshot(window, "prefix-move-dark-zh");

        // Nothing changes before the answer.
        Assert.Equal(before, runtime.SelectedRunner!.Value);
        Assert.Equal(proton.Id, runtime.Prefix!.Id);

        await Assert.IsType<ConfirmDialogViewModel>(dialogs.Open[0].Content).ConfirmCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => runtime.Prefix!.Id != proton.Id && runtime.PrefixChoices.Count == 2);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "prefix-moved-dark-zh");
        Assert.Equal(Wine, runtime.SelectedRunner!.Value);
        Assert.Equal("独立 Prefix：Wine（仅此游戏）", runtime.SelectedPrefixChoice!.Label);

        // Back by picking the kept prefix.
        runtime.SelectedPrefixChoice = runtime.PrefixChoices.Single(c => (Guid)c.Value == proton.Id);
        await AppFixture.WaitUntil(() => runtime.Prefix!.Id == proton.Id);
    });

    [Fact]
    public Task Launch_options_editor_fills_in_the_launch_options() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Launch options are Linux-only.");
        var (app, window, _) = await StartAsync();
        using var _ = app;
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        var games = app.Services.GetRequiredService<LibraryService>();

        // This build has no HDR option.
        await File.WriteAllTextAsync(
            Path.Combine(app.Root, "data", "runners", "proton", "GE-Proton11-16", "proton"),
            "PROTON_ENABLE_WAYLAND PROTON_USE_WINED3D PROTON_NO_NTSYNC PROTON_NO_FSYNC PROTON_NO_ESYNC");

        // Saved before the editor existed: gamescope and MangoHud as separate settings.
        var game = await app.AddScriptGameAsync("素晴らしき日々", translated: true);
        game.Settings = game.Settings with { Gamescope = true, GamescopeArguments = "-W 1920 -H 1080", MangoHud = true };
        await games.UpdateAsync(game);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);

        library.Visible[0].ShowDetailsCommand.Execute(null);
        await AppFixture.WaitUntil(() => library.Detail?.Runtime?.LaunchOptions.Item("proton-wayland").IsVisible == true);
        var runtime = library.Detail!.Runtime!;
        var options = runtime.LaunchOptions;
        Assert.Equal("gamescope -W 1920 -H 1080 -- mangohud %command%", options.Text);
        Assert.True(options.Item("gamescope").IsOn);
        Assert.Equal("1920", options.Item("gamescope-output").WidthText);
        Assert.False(runtime.IsDirty);

        // Switches and fields write the line.
        options.Item("gamescope-game").WidthText = "1280";
        options.Item("gamescope-game").HeightText = "720";
        options.Item("gamescope-fullscreen").IsOn = true;
        options.Item("gamescope-scaler").SelectedChoice = options.Item("gamescope-scaler").ChoiceOptions.Single(c => (string)c.Value == "fit");
        options.Item("proton-wayland").IsOn = true;
        options.Item("gamemode").IsOn = true;
        Assert.Equal("PROTON_ENABLE_WAYLAND=1 gamescope -W 1920 -H 1080 -w 1280 -h 720 -f -S fit -- gamemoderun mangohud %command%", options.Text);
        Assert.True(runtime.CanSave);

        AppFixture.Pump();
        window.GetVisualDescendantsOfType<TabControl>().First().SelectedIndex = 3;
        AppFixture.Pump();
        window.GetVisualDescendantsOfType<Vintner.Views.Runtime.LaunchOptionsEditorView>().Single().BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-launch-options-dark-zh");

        window.GetVisualDescendantsOfType<TextBox>().First(t => t.Text == options.Text).BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-launch-options-top-dark-zh");

        // Only the common options are listed; the others are found by searching or shown on request.
        Assert.False(options.Item("proton-hdr").IsVisible);
        Assert.False(options.Item("gamescope-mouse").IsVisible);
        options.SearchText = "鼠标 速度";
        Assert.True(options.Item("gamescope-mouse").IsVisible);
        Assert.False(options.Item("gamescope").IsVisible);
        options.SearchText = "OLD_GL";
        Assert.True(options.Item("proton-old-gl").IsVisible);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-launch-options-search-dark-zh");
        options.SearchText = "没有这样的选项";
        Assert.True(options.NothingFound);
        options.SearchText = null;
        options.ShowAll = true;
        Assert.True(options.Item("proton-hdr").IsVisible);
        AppFixture.Pump();
        Assert.Contains("在 gamescope 中运行", AppFixture.VisibleTexts(window));
        Assert.Null(options.Item("proton-wayland").Unsupported);
        Assert.Equal("GE-Proton11-16 不支持这个选项，开启后没有效果", options.Item("proton-hdr").Unsupported);
        window.GetVisualDescendantsOfType<TextBlock>().First(t => t.Text == options.Item("proton-hdr").Unsupported && t.DataContext == options.Item("proton-hdr")).BringIntoView();
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-launch-options-unsupported-dark-zh");

        await runtime.SaveWrappersCommand.ExecuteAsync(null);
        var saved = (await games.GetAsync(game.Id))!.Settings;
        Assert.Equal(options.Text, saved.CommandTemplate);
        Assert.Null(saved.Gamescope);
        Assert.Null(saved.MangoHud);
        Assert.False(runtime.IsDirty);

        // Typing into the line updates the switches; gamescope's settings hide with it.
        options.Text = "DXVK_HUD=fps %command% -windowed";
        Assert.False(options.Item("gamescope").IsOn);
        Assert.False(options.Item("gamescope-fullscreen").IsVisible);
        Assert.Equal("fps", options.Item("dxvk-hud").SelectedChoice!.Value);
        Assert.Equal("DXVK_HUD=fps %command% -windowed", options.Text);

        options.Text = "FOO='unterminated %command%";
        Assert.False(options.IsValid);
        Assert.False(runtime.CanSave);
    });

    [Fact]
    public Task Launching_a_windows_game_runs_it_through_the_runner() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Runners are Linux-only.");
        var (app, _, _) = await StartAsync();
        using var _ = app;

        // A fake "wine" that records its environment and then plays for a moment.
        var wine = Directory.GetFiles(Path.Combine(app.Root, "data", "runners", "wine"), "wine", SearchOption.AllDirectories).Single();
        var record = Path.Combine(app.Root, "wine-env.txt");
        await File.WriteAllTextAsync(wine, $"#!/bin/sh\necho \"$WINEPREFIX|$1\" > '{record}'\nsleep 1.5\n");
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(wine, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        await app.Services.GetRequiredService<RunnerService>().SetDefaultAsync(RunnerRef.Latest("Wine-Staging"));

        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        var game = await app.AddScriptGameAsync("Windows Game", translated: true);
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var item = library.Visible[0];
        Assert.True(item.CanLaunch);

        await item.LaunchCommand.ExecuteAsync(null);
        await AppFixture.WaitUntil(() => item.IsIdle && item.Game.PlaytimeSeconds > 0, seconds: 30);

        var prefix = await app.Services.GetRequiredService<PrefixService>().GetAsync((await app.Services.GetRequiredService<LibraryService>().GetAsync(game.Id))!.PrefixId!.Value);
        Assert.Equal($"{prefix!.Path}|{game.LaunchProfiles[0].ResolveExecutablePath(game.InstallDirectory)}", (await File.ReadAllTextAsync(record)).Trim());
        Assert.Equal("wine:managed:wine-11.23-staging-amd64", prefix.LastRunnerId);
        var log = Directory.GetFiles(Path.Combine(app.Root, "state", "logs", "games"), "*.log", SearchOption.AllDirectories).Single();
        Assert.Contains("Runner:    wine-11.23-staging-amd64", await File.ReadAllTextAsync(log), StringComparison.Ordinal);
    });
}
