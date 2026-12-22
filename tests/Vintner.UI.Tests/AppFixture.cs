using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Vintner.Bootstrap;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Infrastructure.Persistence;
using Vintner.Services;

namespace Vintner.UI.Tests;

/// <summary>
/// The app uses process-wide singletons (Localizer, the application's resources), so all UI tests
/// live in one test class and therefore run sequentially.
/// Builds the real composition root against a temporary data directory and
/// offers helpers to render and inspect windows headlessly.
/// </summary>
internal sealed class AppFixture : IDisposable
{
    private readonly string _root;

    /// <param name="onboarding">Show the first-run wizard (otherwise it is marked as done).</param>
    public AppFixture(Action<IServiceCollection>? configure = null, bool onboarding = false)
    {
        // Screenshots show finished layouts, not a frame of an entrance.
        Vintner.Animation.Choreo.Instant = true;
        _root = Path.Combine(Path.GetTempPath(), "vintner-ui-tests-" + Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(
            Path.Combine(_root, "config"),
            Path.Combine(_root, "data"),
            Path.Combine(_root, "cache"),
            Path.Combine(_root, "state"));
        Paths.EnsureCreated();

        // Runners: a fake Steam install and an empty PATH, so results do not depend on the machine.
        // Credentials: a file in the temp directory, never the user's keyring.
        Host = AppHost.Build(Paths, [], services =>
        {
            services.AddSingleton(new Vintner.Core.Runners.RunnerPaths
            {
                ManagedRoot = Path.Combine(_root, "data", "runners"),
                ToolsRoot = Path.Combine(_root, "data", "tools"),
                DownloadsDirectory = Path.Combine(_root, "cache", "downloads"),
                SteamRootCandidates = [Path.Combine(_root, "steam")],
                SearchPath = Path.Combine(_root, "bin"),
            });
            services.AddSingleton<Vintner.Core.Metadata.ICredentialStore>(new Vintner.Core.Security.FileCredentialStore(Paths));
            services.AddSingleton(new Vintner.Core.Steam.SteamEnvironment([Path.Combine(_root, "steam")], IsWindows: false, _ => null));

            // Fonts: an empty "system" font directory instead of the machine's fonts.
            services.AddSingleton(new Vintner.Core.Fonts.FontDirectories([SystemFontsDirectory]));

            // Shortcuts: temporary menu and desktop folders, never the user's.
            services.AddSingleton(new Vintner.Core.Platform.ShortcutDirectories(Path.Combine(_root, "applications"), Path.Combine(_root, "Desktop")));

            // Autostart: remembered by the fixture, never registered with the system.
            services.AddSingleton<Vintner.Core.Platform.IAutostart>(Autostart);

            // Tray: a stand-in the tests turn on and off, never the desktop's.
            services.AddSingleton<Vintner.Core.Platform.ITrayHost>(Tray);
            configure?.Invoke(services);
        });
        Settings = Host.Services.GetRequiredService<ISettingsService>();
        Settings.LoadAsync().GetAwaiter().GetResult();
        if (!onboarding)
        {
            Settings.UpdateAsync(s => s with { OnboardingCompleted = true }).GetAwaiter().GetResult();
        }

        Host.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync().GetAwaiter().GetResult();
    }

    public IAppPaths Paths { get; }

    public FakeAutostart Autostart { get; } = new();

    public FixedTrayHost Tray { get; } = new();

    public IHost Host { get; }

    public IServiceProvider Services => Host.Services;

    public ISettingsService Settings { get; }

    public static string ScreenshotDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "screenshots");

    public async Task ApplySettingsAsync(Func<AppSettings, AppSettings> update)
    {
        await Settings.UpdateAsync(update);
        Pump();
    }

    public void InitializeAppearance() => Services.GetRequiredService<AppearanceService>().Initialize();

    /// <summary>Runs pending dispatcher jobs and renders a frame.</summary>
    public static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    public string Root => _root;

    public string SystemFontsDirectory => Path.Combine(_root, "system-fonts");

    /// <summary>Creates a fake native game (a shell script) and adds it to the library.</summary>
    public async Task<Vintner.Core.Games.Game> AddScriptGameAsync(string title, string script = "sleep 0.1", bool translated = false)
    {
        var directory = Path.Combine(_root, "games", title);
        Directory.CreateDirectory(directory);
        var executable = Path.Combine(directory, translated ? "game.exe" : "start.sh");
        await File.WriteAllTextAsync(executable, "#!/bin/sh\n" + script + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return await Services.GetRequiredService<Vintner.Core.Library.LibraryService>().AddAsync(new Vintner.Core.Library.AddGameRequest
        {
            Title = title,
            Kind = translated ? Vintner.Core.Games.GameKind.Translated : Vintner.Core.Games.GameKind.Native,
            InstallDirectory = directory,
            MainExecutable = executable,
        });
    }

    public static async Task WaitUntil(Func<bool> condition, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not met.");
            }

            Pump();
            await Task.Delay(20);
        }
    }

    /// <summary>Renders a gradient PNG (stand-in for downloaded artwork).</summary>
    public string MakeImage(string name, int width, int height, Avalonia.Media.Color from, Avalonia.Media.Color to)
    {
        var path = Path.Combine(_root, "images", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(width, height));
        using (var context = bitmap.CreateDrawingContext())
        {
            var brush = new Avalonia.Media.LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new Avalonia.Media.GradientStop(from, 0), new Avalonia.Media.GradientStop(to, 1) },
            };
            context.FillRectangle(brush, new Rect(0, 0, width, height));
            context.DrawEllipse(Avalonia.Media.Brushes.White, null, new Point(width * 0.7, height * 0.3), width / 6.0, width / 6.0);
        }

        bitmap.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return path;
    }

    /// <summary>Creates fake runners (a managed GE-Proton, a Steam Proton and a managed Wine) and downloaded DXVK / VKD3D-Proton.</summary>
    public void AddFakeRunners()
    {
        static void Touch(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Empty);
        }

        var managed = Path.Combine(_root, "data", "runners");
        Touch(Path.Combine(managed, "proton", "GE-Proton11-16", "proton"));
        Touch(Path.Combine(managed, "proton", "GE-Proton11-16", Vintner.Core.Runners.RunnerDiscovery.InstalledMarker));
        Touch(Path.Combine(managed, "wine", "wine-11.23-staging-amd64", "bin", "wine"));
        Touch(Path.Combine(managed, "wine", "wine-11.23-staging-amd64", Vintner.Core.Runners.RunnerDiscovery.InstalledMarker));
        Directory.CreateDirectory(Path.Combine(_root, "steam", "steamapps"));
        Touch(Path.Combine(_root, "steam", "steamapps", "common", "Proton 9.0 (Beta)", "proton"));
        Touch(Path.Combine(_root, "bin", "gamemoderun"));

        var components = Path.Combine(_root, "data", "components");
        foreach (var arch in new[] { "x64", "x32" })
        {
            Touch(Path.Combine(components, "dxvk", "dxvk-3.2", arch, "d3d11.dll"));
            Touch(Path.Combine(components, "dxvk", "dxvk-3.2", arch, "dxgi.dll"));
        }

        Touch(Path.Combine(components, "vkd3dproton", "vkd3d-proton-3.2", "x64", "d3d12.dll"));
        Touch(Path.Combine(components, "vkd3dproton", "vkd3d-proton-3.2", "x86", "d3d12.dll"));
    }

    public static string SaveScreenshot(TopLevel topLevel, string name)
    {
        SettleDrops(topLevel);
        AssertFieldsHaveRoom(topLevel, name);
        AssertControlsHaveNames(topLevel, name);
        AssertControlsHaveTemplates(topLevel, name);
        Directory.CreateDirectory(ScreenshotDirectory);
        var path = Path.Combine(ScreenshotDirectory, name + ".png");
        using var frame = topLevel.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered.");
        frame.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return path;
    }

    /// <summary>Screenshot while a dialog is open (kept as its own name for the tests that use it).</summary>
    public static string SaveDialogScreenshot(TopLevel topLevel, string name) => SaveScreenshot(topLevel, name);

    /// <summary>
    /// Vintner has no base theme behind its own: a control type without a control theme
    /// (Themes/*.axaml) would show nothing at all.
    /// </summary>
    internal static void AssertControlsHaveTemplates(TopLevel topLevel, string name)
    {
        var bare = topLevel.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.TemplatedControl>()
            .Where(c => c.IsEffectivelyVisible && c.Template is null)
            .Select(c => c.GetType().Name)
            .Distinct()
            .ToList();
        Assert.True(bare.Count == 0, $"{name}: no control theme for {string.Join(", ", bare)}");
    }

    /// <summary>
    /// A field's focus ring reaches 4.5 px out of it; whatever is next to the field stays 8 px away,
    /// so the ring touches neither text nor other controls. Checked on everything screenshot.
    /// </summary>
    internal static void AssertFieldsHaveRoom(TopLevel topLevel, string name)
    {
        static bool IsField(Visual v) => v is TextBox or ComboBox;
        static object? Scope(Visual v) => (
            v.GetVisualAncestors().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().FirstOrDefault(),
            v.GetVisualAncestors().OfType<UserControl>().LastOrDefault(),
            v.GetVisualAncestors().OfType<Panel>().FirstOrDefault(p => p.Name == "PART_Strip")); // pinned tabs: content scrolls beneath them
        Rect Area(Visual v) => new(v.TranslatePoint(default, topLevel)!.Value, v.Bounds.Size);
        var shown = topLevel.GetVisualDescendants().Where(v => v.IsEffectivelyVisible && v.Bounds.Width > 0 && v.Bounds.Height > 0).ToList();
        var neighbours = shown
            .Where(v => IsField(v) || v is Button or ToggleSwitch or CheckBox || (v is TextBlock { Text.Length: > 0 }))
            .Where(v => !v.GetVisualAncestors().Any(IsField))
            .ToList();
        var tight = new List<string>();
        foreach (var field in shown.Where(v => IsField(v) && !v.GetVisualAncestors().Any(IsField)))
        {
            var room = Area(field).Inflate(7.5);
            tight.AddRange(neighbours
                .Where(v => v != field && Equals(Scope(v), Scope(field)) && Area(v).Intersects(room))
                .Select(v => $"{v.GetType().Name} \"{(v as TextBlock)?.Text}\" {Area(v)} by {field.GetType().Name} {Area(field)}"));
        }

        Assert.True(tight.Count == 0, $"{name}: too close to a field: {string.Join("; ", tight)}");
    }

    /// <summary>Everything the keyboard can reach says what it is to a screen reader. Checked on everything screenshot.</summary>
    private static void AssertControlsHaveNames(TopLevel topLevel, string name)
    {
        var nameless = topLevel.GetVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible && c.TemplatedParent is null && c.Bounds.Width > 0)
            .Where(c => c is Button or TextBox or ComboBox or Slider or ListBoxItem or TabItem)
            .Where(c => string.IsNullOrWhiteSpace(Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(c).GetName()))
            .Select(c => $"{c.GetType().Name} {c.Name} [{string.Join(' ', c.Classes)}] {c.DataContext?.GetType().Name} in {c.GetVisualAncestors().OfType<UserControl>().FirstOrDefault()?.GetType().Name}")
            .Distinct()
            .ToList();
        Assert.True(nameless.Count == 0, $"{name}: no name for screen readers: {string.Join("; ", nameless)}");
    }

    /// <summary>Selection drops move frame by frame; settles them so screenshots show where they end.</summary>
    private static void SettleDrops(TopLevel topLevel)
    {
        Pump();
        foreach (var drop in topLevel.GetVisualDescendants().OfType<Vintner.Controls.SelectionDrop>())
        {
            drop.Advance(2);
            drop.InvalidateVisual();
        }

        Pump();
    }

    public static IEnumerable<string> VisibleTexts(Visual root) =>
        root.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!);

    public void Dispose()
    {
        // As Vintner does when it quits.
        Services.GetRequiredService<Vintner.Core.Tracking.GameSessionService>().StopTrackingAsync().GetAwaiter().GetResult();
        Vintner.Localization.Localizer.Instance.ForgetSubscribers();
        ((IAsyncDisposable)Host).DisposeAsync().AsTask().GetAwaiter().GetResult();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }
}

public sealed class FakeAutostart : Vintner.Core.Platform.IAutostart
{
    public bool IsEnabled { get; set; }

    /// <summary>Thrown instead of changing anything.</summary>
    public Exception? Failure { get; set; }

    public void SetEnabled(bool enabled)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        IsEnabled = enabled;
    }
}
