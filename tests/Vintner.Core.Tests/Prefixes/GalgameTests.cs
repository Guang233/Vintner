using System.Buffers.Binary;
using System.Text;
using Vintner.Core.Fonts;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Prefixes;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Tests.Common;

namespace Vintner.Core.Tests.Prefixes;

public sealed class FontTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vintner-fonts-" + Guid.NewGuid().ToString("N"));

    public FontTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, byte[] data)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    [Fact]
    public void Reads_names_and_coverage()
    {
        var path = Write("gothic.ttf", FontBuilder.Build(new Dictionary<ushort, string> { [0x0409] = "Test Gothic", [0x0411] = "テストゴシック" }, "あア漢abc"));

        var font = FontReader.TryRead(path)!;

        Assert.Equal("Test Gothic", font.Family);
        Assert.Equal("テストゴシック", font.DisplayName("ja"));
        Assert.Equal("Test Gothic", font.DisplayName("en"));
        Assert.True(font.SupportsJapanese);
        Assert.False(font.SupportsChinese);
        Assert.False(font.IsSerif);
        Assert.Null(FontReader.TryRead(Write("not-a-font.ttf", [1, 2, 3, 4, 5, 6, 7, 8])));
    }

    [Fact]
    public void Reads_collections_and_picks_regional_faces()
    {
        var jp = FontBuilder.Build(new Dictionary<ushort, string> { [0x0409] = "Pan CJK JP" }, "あア漢汉这们");
        var sc = FontBuilder.Build(new Dictionary<ushort, string> { [0x0409] = "Pan CJK SC" }, "あア漢汉这们");
        var path = Write("pan.ttc", FontBuilder.Collection(jp, sc));

        var font = FontReader.TryRead(path)!;

        Assert.Equal(["Pan CJK JP", "Pan CJK SC"], font.Faces.Select(f => f.Family));
        Assert.True(font.SupportsJapanese && font.SupportsChinese);
        Assert.Equal("Pan CJK SC", FontService.ChoiceFor(font, "SC").Family);
    }

    [Fact]
    public void Automatic_choices_prefer_regular_regional_fonts()
    {
        FontFileInfo Font(string family, bool ja, bool zh) =>
            new() { Path = Path.Combine(_dir, family + ".ttf"), Faces = [new FontFace(family, new Dictionary<string, string>())], SupportsJapanese = ja, SupportsChinese = zh };
        var fonts = new[]
        {
            Font("Noto Sans CJK JP Bold", true, true),
            Font("Noto Sans CJK JP", true, true),
            Font("Noto Serif CJK JP", true, true),
            Font("Maple Mono NF CN", true, true),
            Font("Noto Sans CJK SC", true, true),
        };

        var choices = FontService.Resolve(fonts, new FontSettings());

        Assert.Equal("Noto Sans CJK JP", choices.JapaneseSans!.Family);
        Assert.Equal("Noto Serif CJK JP", choices.JapaneseSerif!.Family);
        Assert.Equal("Noto Sans CJK SC", choices.Chinese!.Family);
    }
}

public class TemplateTests
{
    private static readonly FontChoices Fonts = new(new FontChoice("/f/sans.ttc", "Noto Sans CJK JP"), new FontChoice("/f/serif.ttc", "Noto Serif CJK JP"), new FontChoice("/f/sans.ttc", "Noto Sans CJK SC"));

    [Fact]
    public void Japanese_replacements_use_sans_and_serif()
    {
        var map = FontReplacements.Build(FontReplacementSet.Japanese, Fonts);

        Assert.Equal("Noto Sans CJK JP", map["ＭＳ ゴシック"]);
        Assert.Equal("Noto Serif CJK JP", map["MS Mincho"]);
        Assert.False(map.ContainsKey("SimSun"));
        Assert.Equal(["/f/sans.ttc", "/f/serif.ttc"], FontReplacements.Files(FontReplacementSet.Japanese, Fonts).Select(f => f.Path));
    }

    [Fact]
    public void Chinese_replacements_cover_japanese_names_too()
    {
        var map = FontReplacements.Build(FontReplacementSet.Chinese, Fonts);

        Assert.Equal("Noto Sans CJK SC", map["SimSun"]);
        Assert.Equal("Noto Sans CJK SC", map["MS Gothic"]);
        Assert.Single(FontReplacements.Files(FontReplacementSet.Chinese, Fonts));
    }

    [Theory]
    [InlineData("サクラノ詩", PrefixTemplate.GalgameJapaneseId)]
    [InlineData("樱之诗 汉化版", PrefixTemplate.GalgameChineseId)]
    [InlineData("魔法使之夜", PrefixTemplate.GalgameChineseId)]
    [InlineData("Sakura no Uta", PrefixTemplate.GalgameJapaneseId)]
    public void Suggests_the_galgame_language(string title, string expected)
    {
        Assert.Equal(expected, PrefixTemplate.SuggestGalgame(title, "/games/x").Id);
    }

    [Fact]
    public void Reg_files_are_escaped_utf16()
    {
        var text = RegFile.Build([(RegFile.ReplacementsKey, new Dictionary<string, string?> { ["ＭＳ ゴシック"] = "Noto \"Sans\"", ["Old"] = null })]);

        Assert.StartsWith("Windows Registry Editor Version 5.00\r\n", text, StringComparison.Ordinal);
        Assert.Contains(@"[HKEY_CURRENT_USER\Software\Wine\Fonts\Replacements]", text, StringComparison.Ordinal);
        Assert.Contains("\"ＭＳ ゴシック\"=\"Noto \\\"Sans\\\"\"\r\n", text, StringComparison.Ordinal);
        Assert.Contains("\"Old\"=-\r\n", text, StringComparison.Ordinal);

        var path = Path.GetTempFileName();
        try
        {
            RegFile.Write(path, text);
            Assert.Equal([0xFF, 0xFE], File.ReadAllBytes(path)[..2]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class LocaleEmulatorTests
{
    [Fact]
    public void Windows_games_with_a_locale_run_through_locale_emulator()
    {
        var directory = Path.Combine(Path.GetTempPath(), "VN");
        var game = new Game { Kind = GameKind.Native, Title = "VN", InstallDirectory = directory, Settings = new LaunchSettings { Locale = "ja_JP" } };
        var profile = new LaunchProfile { GameId = game.Id, IsDefault = true, Executable = "vn.exe", Arguments = "-full" };
        game.LaunchProfiles.Add(profile);
        const string le = @"C:\Tools\LE\LEProc.exe";

        var plan = LaunchPlanBuilder.Build(game, profile, null, isWindows: true, _ => true, _ => true, localeEmulator: le);
        Assert.Equal([le, "-run", Path.Combine(directory, "vn.exe"), "-full"], plan.Command);

        var without = LaunchPlanBuilder.Build(game, profile, null, isWindows: true, p => p != le, _ => true, localeEmulator: le);
        Assert.Equal(Path.Combine(directory, "vn.exe"), without.Command[0]);
        Assert.Contains(without.Notes, n => n.Contains("not configured", StringComparison.Ordinal));
    }
}

public sealed class SteamShortcutTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vintner-shortcuts-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Reads_shortcuts_with_negative_ids_tools_and_prefixes()
    {
        var steam = new FakeSteam(Path.Combine(_dir, "Steam"));
        steam.AddAccount(42, "me");
        var game = Path.Combine(_dir, "games", "サクラノ詩");
        Directory.CreateDirectory(game);
        steam.WriteShortcuts(42,
            (-1332714938, "サクラノ詩", $"\"{game}/sakura.exe\"", $"\"{game}\"", "LANG=ja_JP.UTF-8 %command%"),
            (12345, "Native", "\"/usr/bin/true\"", "\"/usr/bin\"", "-x"));
        const uint unsigned = 2962252358; // -1332714938 as uint
        Directory.CreateDirectory(Path.Combine(steam.Root, "steamapps", "compatdata", unsigned.ToString(System.Globalization.CultureInfo.InvariantCulture), "pfx", "drive_c"));
        File.WriteAllText(Path.Combine(steam.Root, "config", "config.vdf"), $$"""
            "InstallConfigStore"
            {
                "Software" { "Valve" { "Steam" { "CompatToolMapping" { "{{unsigned}}" { "name" "GE-Proton10-34" "config" "" "priority" "250" } } } } }
            }
            """);

        var shortcuts = SteamShortcutImporter.Read(steam.Root, 42);

        Assert.Equal(2, shortcuts.Count);
        var vn = shortcuts[0];
        Assert.Equal(unsigned, vn.AppId);
        Assert.Equal("サクラノ詩", vn.Name);
        Assert.Equal($"{game}/sakura.exe", vn.Executable);
        Assert.Equal(game, vn.StartDirectory);
        Assert.Equal("LANG=ja_JP.UTF-8 %command%", vn.LaunchOptions);
        Assert.Equal("GE-Proton10-34", vn.CompatTool);
        Assert.EndsWith(unsigned.ToString(System.Globalization.CultureInfo.InvariantCulture), vn.CompatDataPath, StringComparison.Ordinal);
        Assert.Null(shortcuts[1].CompatTool);
        Assert.Null(shortcuts[1].CompatDataPath);
        Assert.Empty(SteamShortcutImporter.Read(steam.Root, 7));
    }
}
