using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Settings;
using Vintner.Infrastructure.Settings;

namespace Vintner.Infrastructure.Tests.Settings;

public sealed class JsonSettingsServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private JsonSettingsService CreateService() =>
        new(_temp.Paths, TimeProvider.System, NullLogger<JsonSettingsService>.Instance);

    [Fact]
    public async Task Missing_file_yields_defaults()
    {
        using var service = CreateService();

        await service.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new AppSettings(), service.Current);
        Assert.False(File.Exists(_temp.Paths.SettingsPath));
    }

    [Fact]
    public async Task Update_persists_and_raises_changed()
    {
        using var service = CreateService();
        await service.LoadAsync(TestContext.Current.CancellationToken);
        AppSettings? raised = null;
        service.Changed += (_, s) => raised = s;

        await service.UpdateAsync(
            s => s with { Language = "ja", Appearance = s.Appearance with { Theme = ThemeMode.Dark, CustomAccentColor = "#112233" } },
            TestContext.Current.CancellationToken);

        Assert.NotNull(raised);
        Assert.Equal("ja", raised.Language);

        using var reloaded = CreateService();
        await reloaded.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(service.Current, reloaded.Current);
        Assert.Equal(ThemeMode.Dark, reloaded.Current.Appearance.Theme);
    }

    [Fact]
    public async Task Enums_are_stored_as_camel_case_strings()
    {
        using var service = CreateService();
        await service.UpdateAsync(s => s with { Library = s.Library with { ViewMode = LibraryViewMode.List } },
            TestContext.Current.CancellationToken);

        var json = await File.ReadAllTextAsync(_temp.Paths.SettingsPath, TestContext.Current.CancellationToken);

        Assert.Contains("\"lastPlayed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"list\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unchanged_update_does_not_raise_or_write()
    {
        using var service = CreateService();
        var raised = false;
        service.Changed += (_, _) => raised = true;

        await service.UpdateAsync(s => s, TestContext.Current.CancellationToken);

        Assert.False(raised);
        Assert.False(File.Exists(_temp.Paths.SettingsPath));
    }

    [Fact]
    public async Task Corrupt_file_is_moved_aside_and_defaults_used()
    {
        Directory.CreateDirectory(_temp.Paths.ConfigDirectory);
        await File.WriteAllTextAsync(_temp.Paths.SettingsPath, "{ not json", TestContext.Current.CancellationToken);
        using var service = CreateService();

        await service.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new AppSettings(), service.Current);
        Assert.False(File.Exists(_temp.Paths.SettingsPath));
        Assert.Single(Directory.GetFiles(_temp.Paths.ConfigDirectory, "settings.json.corrupt-*"));
    }

    [Fact]
    public async Task Unknown_properties_are_ignored()
    {
        Directory.CreateDirectory(_temp.Paths.ConfigDirectory);
        await File.WriteAllTextAsync(_temp.Paths.SettingsPath, """{ "language": "ja", "futureOption": 42 }""",
            TestContext.Current.CancellationToken);
        using var service = CreateService();

        await service.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("ja", service.Current.Language);
    }
}
