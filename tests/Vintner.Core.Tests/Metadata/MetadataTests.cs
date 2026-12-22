using Vintner.Core.Games;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;

namespace Vintner.Core.Tests.Metadata;

public class TitleMatcherTests
{
    [Theory]
    [InlineData("MyGameTitle", "my game title")]
    [InlineData("my_game-title v1.2.3", "my game title")]
    [InlineData("Ｈｏｌｌｏｗ　Ｋｎｉｇｈｔ", "hollow knight")]
    [InlineData("[汉化组] サクラノ詩 (DL版) 汉化版", "サクラノ詩")]
    [InlineData("Game Setup x64", "game")]
    [InlineData("STEINS;GATE", "steins gate")]
    [InlineData("千恋＊万花 体验版", "千恋 万花 体验版")]
    public void Normalizes_names(string input, string expected)
    {
        Assert.Equal(expected, TitleMatcher.Normalize(input));
    }

    [Theory]
    [InlineData("Hollow Knight", "Hollow Knight", 1.0, 1.0)]
    [InlineData("hollow_knight", "Hollow Knight", 1.0, 1.0)]
    [InlineData("Hollow Knight", "Hollow Knight: Silksong", 0.75, 0.95)]
    [InlineData("サクラノ詩", "サクラノ詩 Re:Graphic Append Disc", 0.0, 0.80)]
    [InlineData("Stardew Valley", "Celeste", 0.0, 0.6)]
    public void Similarity_is_in_expected_range(string a, string b, double min, double max)
    {
        Assert.InRange(TitleMatcher.Similarity(a, b), min, max);
    }

    [Fact]
    public void Subtitled_titles_count_as_the_main_title()
    {
        Assert.True(TitleMatcher.IsMainTitleOf("サクラノ詩", "サクラノ詩－櫻の森の上を舞う－"));
        Assert.True(TitleMatcher.IsMainTitleOf("Sakura no Uta", "Sakura no Uta -Sakura no Mori no Ue o Mau-"));
        Assert.False(TitleMatcher.IsMainTitleOf("Sakura", "Sakura no Uta"));
    }

    private static MetadataCandidate C(MetadataProviderId provider, string id, double confidence) =>
        new() { Provider = provider, ExternalId = id, Title = id, Confidence = confidence };

    [Fact]
    public void Picks_exact_match_even_when_another_source_also_matches_exactly()
    {
        var pick = TitleMatcher.PickAutomatic(
            [C(MetadataProviderId.Steam, "367520", 1), C(MetadataProviderId.Bangumi, "209250", 1), C(MetadataProviderId.Steam, "1030300", 0.93)],
            [MetadataProviderId.Steam, MetadataProviderId.Bangumi]);

        Assert.Equal("367520", pick!.ExternalId);
    }

    [Fact]
    public void Requires_a_clear_lead_within_a_provider()
    {
        Assert.Null(TitleMatcher.PickAutomatic([C(MetadataProviderId.Vndb, "v1", 0.93), C(MetadataProviderId.Vndb, "v2", 0.88)]));
        Assert.Null(TitleMatcher.PickAutomatic([C(MetadataProviderId.Vndb, "v1", 1), C(MetadataProviderId.Vndb, "v2", 1)]));
        Assert.Null(TitleMatcher.PickAutomatic([C(MetadataProviderId.Vndb, "v1", 0.85)]));
        Assert.Equal("v1", TitleMatcher.PickAutomatic([C(MetadataProviderId.Vndb, "v1", 0.93), C(MetadataProviderId.Vndb, "v2", 0.80)])!.ExternalId);
    }

    [Fact]
    public void Scores_against_every_title_and_alias()
    {
        var clues = new MetadataClues { Title = "樱之诗", AlternateNames = ["Sakura no Uta"] };
        var candidate = new MetadataCandidate
        {
            Provider = MetadataProviderId.Vndb,
            ExternalId = "v562",
            Title = "Sakura no Uta -Sakura no Mori no Ue o Mau-",
            OriginalTitle = "サクラノ詩－櫻の森の上を舞う－",
            Titles = ["樱之诗 −于樱之森上飞舞−", "Sakuuta"],
        };

        Assert.True(TitleMatcher.Score(clues, candidate) >= 0.9);
    }

    [Theory]
    [InlineData("2017 年 2 月 24 日", 2017)]
    [InlineData("24 Feb, 2017", 2017)]
    [InlineData("TBA", null)]
    public void Parses_years(string text, int? year)
    {
        Assert.Equal(year, TitleMatcher.ParseYear(text));
    }
}

public class MetadataTextTests
{
    [Fact]
    public void Strips_vndb_codes_and_spoilers()
    {
        var text = MetadataText.FromVndb("A story by [url=/p1]Studio[/url].\n[spoiler]The twist.[/spoiler]\n\n\n[b]Bold[/b]");

        Assert.Equal("A story by Studio.\n\nBold", text);
    }

    [Fact]
    public void Converts_store_html()
    {
        var text = MetadataText.FromHtml("<h2>About</h2><p>Explore &amp; fight.<br>More</p><ul><li>One</li><li>Two</li></ul>");

        Assert.Equal("About\nExplore & fight.\nMore\n\n• One\n• Two", text);
    }
}

public sealed class VisualNovelHintsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vintner-vn-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Detects_engines_and_kana()
    {
        Directory.CreateDirectory(_dir);
        Assert.False(VisualNovelHints.Detect(_dir, "Some Game"));
        Assert.True(VisualNovelHints.Detect(_dir, "サクラノ詩"));

        File.WriteAllText(Path.Combine(_dir, "data.xp3"), string.Empty);
        Assert.True(VisualNovelHints.Detect(_dir, "Some Game"));
    }

    [Theory]
    [InlineData("Sakura.hcb")]
    [InlineData("BHVC.exe")]
    [InlineData("RealLive.exe")]
    public void Detects_more_engines(string file)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, file), string.Empty);
        Assert.True(VisualNovelHints.Detect(_dir, "Some Game"));
    }
}

public class MergeTests
{
    private static MetadataDetails Vndb() => new()
    {
        Provider = MetadataProviderId.Vndb,
        ExternalId = "v562",
        Title = "Sakura no Uta",
        OriginalTitle = "サクラノ詩",
        LocalizedTitles = new Dictionary<string, string> { ["ja"] = "サクラノ詩", ["zh-Hans"] = "樱之诗", ["en"] = "Sakura no Uta" },
        Description = "English description",
        ReleaseDate = "2015-10-23",
        Developers = ["Makura"],
        Tags = ["Drama", "School"],
        Screenshots = [new MediaRef { Url = "https://example.invalid/1.jpg" }],
    };

    private static MetadataDetails Bangumi() => new()
    {
        Provider = MetadataProviderId.Bangumi,
        ExternalId = "123",
        Title = "樱之诗",
        OriginalTitle = "サクラノ詩",
        Description = "中文简介",
        Publishers = ["枕"],
        Tags = ["Galgame"],
    };

    [Fact]
    public void Uses_interface_language_title_and_native_description()
    {
        var game = new Game { Title = "sakuuta" };

        MetadataService.Merge(game, Vndb(), [Bangumi()], TitleLanguage.Interface, "zh-Hans");

        Assert.Equal("樱之诗", game.Title);
        Assert.Equal("サクラノ詩", game.OriginalTitle);
        Assert.Equal("中文简介", game.Description);
        Assert.Equal("2015-10-23", game.ReleaseDate);
        Assert.Equal(["Makura"], game.Developers);
        Assert.Equal(["枕"], game.Publishers);
        Assert.Equal(["Drama", "School", "Galgame"], game.Tags);
        Assert.Single(game.Screenshots);
        Assert.Equal(MetadataStatus.Matched, game.MetadataStatus);
    }

    [Fact]
    public void Original_title_preference_and_english_description()
    {
        var game = new Game { Title = "x" };

        MetadataService.Merge(game, Vndb(), [Bangumi()], TitleLanguage.Original, "en");

        Assert.Equal("サクラノ詩", game.Title);
        Assert.Null(game.OriginalTitle); // same as the title
        Assert.Equal("English description", game.Description);
    }

    [Fact]
    public void Locked_fields_are_kept()
    {
        var game = new Game { Title = "My title", Description = "Mine", Tags = ["mine"] };
        game.Lock(MetadataFields.Title);
        game.Lock(MetadataFields.Description);
        game.Lock(MetadataFields.Tags);

        MetadataService.Merge(game, Vndb(), [], TitleLanguage.Interface, "en");

        Assert.Equal("My title", game.Title);
        Assert.Equal("Mine", game.Description);
        Assert.Equal(["mine"], game.Tags);
        Assert.Equal(["Makura"], game.Developers);
    }
}

public class HeroArtworkTests
{
    private static MediaRef Shot(int n, bool? safe = true, int? width = 1280, int? height = 720, bool nsfw = false) =>
        new() { Url = $"https://example.invalid/{n}.jpg", IsSafe = safe, Width = width, Height = height, IsNsfw = nsfw };

    [Fact]
    public void The_games_own_background_comes_first()
    {
        var hero = new MediaRef { Url = "https://example.invalid/hero.jpg" };
        Assert.Same(hero, HeroArtwork.For(new Game { Title = "A", Hero = hero, Screenshots = [Shot(1)] }));
    }

    [Fact]
    public void Without_one_an_early_wide_safe_screenshot_stands_in()
    {
        // Not safe, too narrow, unrated but NSFW: skipped; the fourth is the first that fits.
        var shots = new[] { Shot(1, safe: false), Shot(2, width: 600, height: 800), Shot(3, safe: null, nsfw: true), Shot(4), Shot(5) };
        Assert.Equal("https://example.invalid/4.jpg", HeroArtwork.For(new Game { Title = "A", Screenshots = [.. shots] })?.Url);

        // Later screenshots may give the story away: only the first few are looked at.
        Assert.Null(HeroArtwork.FromScreenshots([Shot(1, safe: false), Shot(2, safe: false), Shot(3, safe: false), Shot(4, safe: false), Shot(5)]));

        // Saved before sources reported ratings and sizes: the NSFW flag decides.
        Assert.NotNull(HeroArtwork.FromScreenshots([Shot(1, safe: null, width: null, height: null)]));
    }

    [Fact]
    public void Without_a_fitting_screenshot_the_cover_stands_in()
    {
        var cover = new MediaRef { Url = "https://example.invalid/cover.jpg" };
        Assert.Same(cover, HeroArtwork.For(new Game { Title = "A", Cover = cover, Screenshots = [Shot(1, safe: false)] }));
        Assert.Null(HeroArtwork.For(new Game { Title = "A" }));
    }

    [Fact]
    public void A_removed_background_stays_removed()
    {
        var game = new Game { Title = "A", Cover = new MediaRef { Url = "https://example.invalid/cover.jpg" }, Screenshots = [Shot(1)] };
        game.Lock(MetadataFields.Hero);
        Assert.Null(HeroArtwork.For(game));
    }
}
