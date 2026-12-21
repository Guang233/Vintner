using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Settings;

namespace Vintner.Core.Tests.Prefixes;

/// <summary>The user's own templates (docs/modules/03-prefix.md §4.1).</summary>
public sealed class PrefixTemplateServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vintner-templates-").FullName;
    private readonly Settings _settings = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Settings : ISettingsService
    {
        public AppSettings Current { get; private set; } = new();

        public event EventHandler<AppSettings>? Changed;

        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpdateAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default)
        {
            Current = update(Current);
            Changed?.Invoke(this, Current);
            return Task.CompletedTask;
        }
    }

    private PrefixTemplateService Service() => new(
        new AppPaths(Path.Combine(_root, "config"), Path.Combine(_root, "data"), Path.Combine(_root, "cache"), Path.Combine(_root, "state")),
        _settings,
        NullLogger<PrefixTemplateService>.Instance);

    private static PrefixTemplate Template(string name, string? locale = "ja_JP.UTF-8") => new(
        string.Empty, locale, FontReplacementSet.Japanese, ["quartz"], name, new Dictionary<string, string> { ["WINEDLLOVERRIDES"] = "d3dx9_43=n,b" });

    [Fact]
    public async Task Templates_are_kept_in_the_config_directory_and_come_back()
    {
        using var service = Service();
        var changes = 0;
        service.Changed += (_, _) => changes++;

        var saved = await service.SaveAsync(Template("  老日文游戏  "), TestContext.Current.CancellationToken);

        Assert.StartsWith("user-", saved.Id, StringComparison.Ordinal);
        Assert.Equal("老日文游戏", saved.Name);
        Assert.Equal(1, changes);
        Assert.Equal(saved, service.Find(saved.Id));
        Assert.Equal(PrefixTemplate.BuiltIn.Count + 1, service.All.Count);
        var json = await File.ReadAllTextAsync(Path.Combine(_root, "config", PrefixTemplateService.FileName), TestContext.Current.CancellationToken);
        Assert.Contains("\"name\": \"老日文游戏\"", json, StringComparison.Ordinal); // readable, not escaped
        Assert.Contains("\"fonts\": \"japanese\"", json, StringComparison.Ordinal);

        // Edited in place, then read back by another start.
        await service.SaveAsync(saved with { Locale = "zh_CN.UTF-8" }, TestContext.Current.CancellationToken);
        using var again = Service();
        var loaded = Assert.Single(again.User);
        Assert.Equal(saved with { Locale = "zh_CN.UTF-8" }, loaded);
        Assert.Equal("d3dx9_43=n,b", loaded.Environment!["WINEDLLOVERRIDES"]);
    }

    [Fact]
    public async Task Built_in_templates_cannot_be_changed_only_copied()
    {
        using var service = Service();
        var legacy = PrefixTemplate.Find(PrefixTemplate.LegacyId)!;
        Assert.True(legacy.IsBuiltIn);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync(legacy with { Name = "Mine" }, TestContext.Current.CancellationToken));

        var copy = await service.SaveAsync(PrefixTemplateService.CopyOf(legacy, "Mine"), TestContext.Current.CancellationToken);
        Assert.False(copy.IsBuiltIn);
        Assert.Equal(legacy.Verbs, copy.Verbs);
    }

    [Theory]
    [InlineData("", "ja_JP.UTF-8", "quartz", "A", TemplateProblem.NameMissing)]
    [InlineData("Name", "japanese", "quartz", "A", TemplateProblem.LocaleInvalid)]
    [InlineData("Name", "ja_JP.UTF-8", "rm -rf", "A", TemplateProblem.VerbInvalid)]
    [InlineData("Name", "ja_JP.UTF-8", "quartz", "1ST", TemplateProblem.VariableInvalid)]
    public void Invalid_templates_are_reported(string name, string locale, string verb, string variable, TemplateProblem problem)
    {
        var template = new PrefixTemplate(string.Empty, locale, FontReplacementSet.None, [verb], name, new Dictionary<string, string> { [variable] = "1" });
        Assert.Contains(problem, PrefixTemplateService.Validate(template));
    }

    [Theory]
    [InlineData("ja_JP.UTF-8")]
    [InlineData("zh_CN.utf8")]
    [InlineData("C.UTF-8")]
    [InlineData("sr_RS@latin")]
    [InlineData(null)]
    public void Usual_locales_and_settings_verbs_are_valid(string? locale)
    {
        var template = new PrefixTemplate(string.Empty, locale, FontReplacementSet.None, ["vcrun2008", "win10", "renderer=vulkan"], "Name");
        Assert.Empty(PrefixTemplateService.Validate(template));
    }

    [Fact]
    public async Task An_exported_template_is_imported_as_a_new_one()
    {
        using var service = Service();
        var saved = await service.SaveAsync(Template("Shared"), TestContext.Current.CancellationToken);
        var file = Path.Combine(_root, "shared.json");
        await PrefixTemplateService.ExportAsync(saved, file, TestContext.Current.CancellationToken);

        var imported = Assert.Single(await service.ImportAsync(file, TestContext.Current.CancellationToken));

        Assert.NotEqual(saved.Id, imported.Id);
        Assert.Equal(saved with { Id = imported.Id }, imported);
        Assert.Equal(2, service.User.Count);

        await File.WriteAllTextAsync(file, "not json", TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(file, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_damaged_file_is_set_aside_instead_of_lost()
    {
        var path = Path.Combine(_root, "config", PrefixTemplateService.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{ \"templates\": [", TestContext.Current.CancellationToken);

        using var service = Service();

        Assert.Empty(service.User);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, PrefixTemplateService.FileName + ".corrupt-*"));
    }

    [Fact]
    public async Task Visual_novels_get_the_chosen_template_until_it_is_deleted()
    {
        using var service = Service();
        var mine = await service.SaveAsync(Template("Mine"), TestContext.Current.CancellationToken);
        Assert.Equal(PrefixTemplate.GalgameChineseId, service.ForVisualNovel("樱之诗 汉化版", "/games/x").Id);

        await _settings.UpdateAsync(s => s with { Fonts = s.Fonts with { GalgameTemplateId = mine.Id } }, TestContext.Current.CancellationToken);
        Assert.Equal(mine.Id, service.ForVisualNovel("樱之诗 汉化版", "/games/x").Id);

        await service.DeleteAsync(mine.Id, TestContext.Current.CancellationToken);
        Assert.Null(_settings.Current.Fonts.GalgameTemplateId);
        Assert.Equal(PrefixTemplate.GalgameJapaneseId, service.ForVisualNovel("サクラノ詩", "/games/x").Id);
    }

    [Fact]
    public void A_prefixs_setup_becomes_a_template()
    {
        using var service = Service();
        var prefix = new Prefix
        {
            TemplateId = PrefixTemplate.GalgameChineseId,
            Settings = new Vintner.Core.Launching.LaunchSettings
            {
                Locale = "zh_CN.UTF-8",
                Environment = new() { ["DXVK_HUD"] = "fps", ["REMOVED"] = null },
            },
        };

        var template = service.FromPrefix(prefix, ["quartz", "quartz", "lavfilters"], "汉化游戏");

        Assert.Equal("zh_CN.UTF-8", template.Locale);
        Assert.Equal(FontReplacementSet.Chinese, template.Fonts);
        Assert.Equal(["quartz", "lavfilters"], template.Verbs);
        Assert.Equal(["DXVK_HUD"], template.Environment!.Keys);
        Assert.Empty(PrefixTemplateService.Validate(template));
    }
}
