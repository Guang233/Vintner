using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Net;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.ViewModels;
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
            Task.FromResult<IReadOnlyList<ReleaseInfo>>(repository != "MrLGamer/proton-anime"
                ? []
                :
                [
                    Release("Anime-Proton11-8", DateTimeOffset.UtcNow.AddDays(-8)),
                    Release("Anime-Proton11-7", DateTimeOffset.UtcNow.AddDays(-29)),
                ]);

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
        Assert.Contains("自动 · GE-Proton11-16", runtime.DefaultChoices.Select(c => c.Label));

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

        runtime.SelectedTab = 3;
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "runtime-tools-dark-zh");
        Assert.Contains("umu-run", AppFixture.VisibleTexts(window));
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
        Assert.StartsWith("Global default · GE-Proton11-16", runtime.SelectedRunner!.Label, StringComparison.Ordinal);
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

        // A Wine prefix offers the downloaded components.
        await AppFixture.WaitUntil(() => runtime.IsWinePrefix && runtime.Components.Count == 3);
        var dxvk = runtime.Components[0];
        Assert.Equal("DXVK", dxvk.Name);
        Assert.Equal(["Off (Wine built-in)", "3.2"], dxvk.Options.Select(o => o.Label));
        Assert.Equal(["Off (Wine built-in)"], runtime.Components[2].Options.Select(o => o.Label));

        // Wine: no Proton options, DXVK's still apply.
        Assert.False(runtime.LaunchOptions.Item("proton-wayland").IsVisible);
        Assert.True(runtime.LaunchOptions.Item("dxvk-hud").IsVisible);
        window.GetVisualDescendantsOfType<ScrollViewer>().First(s => s.Extent.Height > s.Viewport.Height).Offset = new Avalonia.Vector(0, 380);
        AppFixture.Pump();
        AppFixture.SaveScreenshot(window, "detail-runtime-wine-dark-en");
        Assert.Contains("Direct3D 8–11 on Vulkan", AppFixture.VisibleTexts(window));
    });

    [Fact]
    public Task Launch_options_editor_fills_in_the_launch_options() => Ui.Run(async () =>
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Launch options are Linux-only.");
        var (app, window, _) = await StartAsync();
        using var _ = app;
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        var games = app.Services.GetRequiredService<LibraryService>();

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
        Assert.Contains("在 gamescope 中运行", AppFixture.VisibleTexts(window));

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
