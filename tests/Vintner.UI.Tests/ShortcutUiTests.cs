using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Library;
using Vintner.Core.Platform;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.Views;

namespace Vintner.UI.Tests;

/// <summary>Desktop shortcuts (FR-LIB-09).</summary>
public sealed class ShortcutUiTests
{
    [Fact]
    public Task Shortcuts_are_created_and_removed_with_the_game() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Language = "zh-Hans" });
        app.InitializeAppearance();
        var game = await app.AddScriptGameAsync("Hollow Knight");
        var main = app.Services.GetRequiredService<MainWindowViewModel>();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var library = app.Services.GetRequiredService<LibraryPageViewModel>();
        await AppFixture.WaitUntil(() => library.Visible.Count == 1);
        var shortcuts = app.Services.GetRequiredService<DesktopShortcuts>();
        var item = library.Visible[0];

        await item.CreateMenuShortcutCommand.ExecuteAsync(null);
        await item.CreateDesktopShortcutCommand.ExecuteAsync(null);

        var menu = shortcuts.PathFor(game, ShortcutLocation.Menu);
        Assert.StartsWith(app.Root, menu, StringComparison.Ordinal);
        Assert.True(File.Exists(menu));
        Assert.True(File.Exists(shortcuts.PathFor(game, ShortcutLocation.Desktop)));
        if (DesktopShortcuts.UsesDesktopEntries)
        {
            var entry = await File.ReadAllTextAsync(menu);
            Assert.Contains($"launch {game.Id}", entry, StringComparison.Ordinal);
            var icon = entry.Split('\n').Single(l => l.StartsWith("Icon=", StringComparison.Ordinal))["Icon=".Length..];
            Assert.True(File.Exists(icon));
        }

        await AppFixture.WaitUntil(() => AppFixture.VisibleTexts(window).Any(t => t.StartsWith("已创建快捷方式", StringComparison.Ordinal)));

        await app.Services.GetRequiredService<LibraryService>().DeleteAsync(game.Id, deleteFiles: false);
        Assert.False(File.Exists(menu));
        Assert.False(File.Exists(shortcuts.PathFor(game, ShortcutLocation.Desktop)));
    });
}
