using Avalonia.Media;
using Vintner.Services;

namespace Vintner.UI.Tests;

/// <summary>The color taken from a game's artwork for the collapsed hero.</summary>
public sealed class ArtworkColorTests
{
    [Fact]
    public void A_vivid_part_beats_a_larger_gray_one_and_hues_are_not_mixed()
    {
        var gray = Enumerable.Repeat(Color.FromRgb(120, 120, 124), 700);
        var red = Enumerable.Repeat(Color.FromRgb(200, 40, 40), 200);
        var green = Enumerable.Repeat(Color.FromRgb(40, 180, 60), 100);

        var color = ArtworkColor.Of(gray.Concat(red).Concat(green))!.Value;

        Assert.InRange(color.R, 190, 200);
        Assert.InRange(color.G, 38, 45);
    }

    [Fact]
    public void A_gray_picture_has_no_color() =>
        Assert.Null(ArtworkColor.Of(Enumerable.Repeat(Color.FromRgb(90, 90, 91), 100)));

    [Theory]
    [InlineData("#FFFF00")]
    [InlineData("#FFFFFF")]
    [InlineData("#00FFFF")]
    public Task White_text_reads_on_any_surface(string from) => Ui.Run(() =>
    {
        foreach (var stop in ((IGradientBrush)ArtworkColor.Surface(Color.Parse(from))).GradientStops)
        {
            static double Linear(byte v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow(((v / 255.0) + 0.055) / 1.055, 2.4);
            var luminance = (0.2126 * Linear(stop.Color.R)) + (0.7152 * Linear(stop.Color.G)) + (0.0722 * Linear(stop.Color.B));
            Assert.True(1.05 / (luminance + 0.05) >= 4.5);
        }

        return Task.CompletedTask;
    });
}
