using Vintner.Core.Localization;

namespace Vintner.Core.Tests.Localization;

public class UiLanguageTests
{
    [Theory]
    [InlineData("zh_CN.UTF-8", "zh-CN")]
    [InlineData("ja_JP.UTF-8", "ja-JP")]
    [InlineData("de_DE@euro", "de-DE")]
    [InlineData("en", "en")]
    [InlineData("C", null)]
    [InlineData("POSIX", null)]
    [InlineData("C.UTF-8", null)]
    public void NormalizePosixLocale_converts_to_culture_names(string input, string? expected)
    {
        Assert.Equal(expected, UiLanguage.NormalizePosixLocale(input));
    }

    [Fact]
    public void FromPosixEnvironment_reads_LANGUAGE_list_then_first_locale_variable()
    {
        var env = new Dictionary<string, string?>
        {
            ["LANGUAGE"] = "ja:en",
            ["LC_ALL"] = null,
            ["LC_MESSAGES"] = "zh_CN.UTF-8",
            ["LANG"] = "en_US.UTF-8",
        };

        var result = UiLanguage.FromPosixEnvironment(name => env.GetValueOrDefault(name));

        Assert.Equal(["ja", "en", "zh-CN"], result);
    }

    [Theory]
    [InlineData(new[] { "zh-CN" }, "zh-Hans")]
    [InlineData(new[] { "zh-SG" }, "zh-Hans")]
    [InlineData(new[] { "zh-TW" }, "zh-Hans")] // no zh-Hant translation yet: falls back to Simplified
    [InlineData(new[] { "ja-JP" }, "ja")]
    [InlineData(new[] { "en-GB" }, "en")]
    [InlineData(new[] { "fr-FR", "ja-JP" }, "ja")]
    [InlineData(new[] { "fr-FR" }, "en")]
    [InlineData(new[] { "not-a-culture-xx" }, "en")]
    [InlineData(new string[0], "en")]
    public void Resolve_picks_first_supported_language(string[] preferences, string expected)
    {
        Assert.Equal(expected, UiLanguage.Resolve(preferences));
    }

    [Fact]
    public void ResolveSetting_uses_explicit_setting_over_system()
    {
        Assert.Equal("ja", UiLanguage.ResolveSetting("ja", () => ["zh-CN"]));
    }

    [Fact]
    public void ResolveSetting_follows_system_when_set_to_system()
    {
        Assert.Equal("zh-Hans", UiLanguage.ResolveSetting(UiLanguage.System, () => ["zh-CN"]));
        Assert.Equal("zh-Hans", UiLanguage.ResolveSetting(null, () => ["zh-CN"]));
    }
}
