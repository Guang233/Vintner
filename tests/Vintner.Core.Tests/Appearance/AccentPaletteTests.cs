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
