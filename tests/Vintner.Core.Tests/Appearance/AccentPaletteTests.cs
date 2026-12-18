using Vintner.Core.Appearance;

namespace Vintner.Core.Tests.Appearance;

public class AccentPaletteTests
{
    [Theory]
    [InlineData("#8E2C48")]
    [InlineData("#0078D7")]
    [InlineData("#D45E97")]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    public void Hsl_round_trip_is_stable(string hex)
    {
        var color = RgbColor.FromHex(hex);
        var (h, s, l) = AccentPalette.ToHsl(color);

        var back = AccentPalette.FromHsl(h, s, l);

        Assert.Equal(color, back);
    }

    [Theory]
    [InlineData("#FFF6A0")] // very light yellow
    [InlineData("#050510")] // nearly black
    [InlineData("#FFFFFF")]
    public void Normalize_clamps_lightness_into_readable_range(string hex)
    {
        var normalized = AccentPalette.Normalize(RgbColor.FromHex(hex));
        var (_, _, l) = AccentPalette.ToHsl(normalized);

        Assert.InRange(l, AccentPalette.MinLightness - 0.01, AccentPalette.MaxLightness + 0.01);
    }

    [Fact]
    public void Normalize_keeps_colors_already_in_range()
    {
        var brand = AccentPalette.Brand;

        Assert.Equal(brand, AccentPalette.Normalize(brand));
    }

    [Theory]
    [InlineData("#8e2c48", true)]
    [InlineData("8E2C48", true)]
    [InlineData("#8E2C4", false)]
    [InlineData("#GGGGGG", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryParseHex_validates_input(string? input, bool expected)
    {
        Assert.Equal(expected, RgbColor.TryParseHex(input, out _));
    }

    [Fact]
    public void ToHex_is_uppercase_with_hash()
    {
        Assert.Equal("#8E2C48", RgbColor.FromHex("#8e2c48").ToHex());
    }
}

public class AccentRampTests
{
    private static Dictionary<string, string[]> FigmaColors()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "design", "tokens.json");
            if (File.Exists(path))
            {
                var colors = System.Text.Json.JsonElement.Parse(File.ReadAllText(path)).GetProperty("color");
                return colors.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(v => v.GetString()!).ToArray());
            }
        }

        throw new FileNotFoundException("design/tokens.json not found.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Brand_ramp_reproduces_the_figma_accent_tokens(bool dark)
    {
        var figma = FigmaColors();
        var tokens = AccentPalette.CreateTokens(AccentPalette.CreateRamp(AccentPalette.Brand), dark);

        Assert.Equal(8, tokens.Count);
        foreach (var token in tokens)
        {
            var expected = figma[token.Name][dark ? 1 : 0];
            var actual = token.Alpha == 0xFF ? token.Color.ToHex() : token.Color.ToHex() + token.Alpha.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData("#3584E4")] // GNOME blue
    [InlineData("#3DAEE9")] // KDE Breeze blue
    [InlineData("#0078D7")] // Windows blue
    [InlineData("#F5C211")] // GNOME yellow (light)
    [InlineData("#2E7D32")] // dark green
    public void Ramp_keeps_the_source_hue_and_the_brand_lightness(string hex)
    {
        var source = RgbColor.FromHex(hex);
        var (sourceHue, _, _) = AccentPalette.ToHsl(source);
        var ramp = AccentPalette.CreateRamp(source);
        var brand = AccentPalette.CreateRamp(AccentPalette.Brand);

        Assert.Equal(9, ramp.Count);
        for (var i = 0; i < ramp.Count; i++)
        {
            var (h, _, l) = AccentPalette.ToHsl(ramp[i]);
            var (_, _, brandL) = AccentPalette.ToHsl(brand[i]);
            Assert.Equal(brandL, l, 0.01);
            var hueDistance = Math.Abs(((h - sourceHue + 540) % 360) - 180);
            Assert.True(hueDistance < 6, $"step {(i + 1) * 100}: hue {h:F1} vs source {sourceHue:F1}");
        }
    }

    [Fact]
    public void Gray_accent_gives_a_gray_ramp()
    {
        var ramp = AccentPalette.CreateRamp(RgbColor.FromHex("#808080"));

        Assert.All(ramp, c => Assert.True(c.R == c.G && c.G == c.B, c.ToHex()));
    }
}
