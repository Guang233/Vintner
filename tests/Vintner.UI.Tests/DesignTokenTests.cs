using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Animation;
using Vintner.Core.Appearance;
using Vintner.Core.Settings;

namespace Vintner.UI.Tests;

/// <summary>
/// The theme resources and springs must match the design export (design/tokens.json),
/// which mirrors the Figma variables.
/// </summary>
public sealed class DesignTokenTests
{
    private static JsonElement Tokens { get; } = LoadTokens();

    private static JsonElement LoadTokens()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "design", "tokens.json");
            if (File.Exists(path))
            {
                return JsonElement.Parse(File.ReadAllText(path));
            }
        }

        throw new FileNotFoundException("design/tokens.json not found above the test output directory.");
    }

    [Fact]
    public Task Theme_resources_match_tokens_in_light_and_dark() => Ui.Run(() =>
    {
        // The generated dictionary itself: the app-level accent tokens may have been replaced by other tests.
        var app = (ResourceDictionary)AvaloniaXamlLoader.Load(new Uri("avares://Vintner/Themes/Tokens.axaml"));
        var mismatches = new List<string>();
        foreach (var (theme, mode) in new[] { (ThemeVariant.Light, 0), (ThemeVariant.Dark, 1) })
        {
            foreach (var token in Tokens.GetProperty("color").EnumerateObject())
            {
                var key = "Vt" + string.Concat(token.Name.Split('/', '-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
                var hex = token.Value[mode].GetString()!;
                var expected = Color.Parse(hex.Length == 9 ? "#" + hex[7..] + hex[1..7] : hex);
                if (!app.TryGetResource(key, theme, out var brush) || brush is not ISolidColorBrush solid || solid.Color != expected)
                {
                    mismatches.Add($"{theme} {key}: expected {expected}, got {brush}");
                }
            }
        }

        Assert.Empty(mismatches);
        Assert.True(app.TryGetResource("VtShadowFloat", ThemeVariant.Dark, out var shadow) && shadow is BoxShadows { Count: 2 });
        Assert.True(app.TryGetResource("VtRadiusMd", null, out var radius) && radius is CornerRadius { TopLeft: 12 });
        Assert.True(app.TryGetResource("VtDurationFast", null, out var fast) && fast is TimeSpan { TotalMilliseconds: 160 });
        return Task.CompletedTask;
    });

    [Fact]
    public Task Accent_tokens_follow_the_chosen_accent_in_both_themes() => Ui.Run(async () =>
    {
        using var app = new AppFixture();
        await app.ApplySettingsAsync(s => s with { Appearance = s.Appearance with { Accent = AccentMode.Custom, CustomAccentColor = "#3584E4" } });
        app.InitializeAppearance();

        var ramp = AccentPalette.CreateRamp(RgbColor.FromHex("#3584E4"));
        AssertAccent(ThemeVariant.Light, ramp[6]);
        AssertAccent(ThemeVariant.Dark, ramp[4]);

        await app.ApplySettingsAsync(s => s with { Appearance = s.Appearance with { Accent = AccentMode.Brand } });
        AppFixture.Pump();
        AssertAccent(ThemeVariant.Light, AccentPalette.Brand);
        AssertAccent(ThemeVariant.Dark, RgbColor.FromHex("#B83F66"));

        static void AssertAccent(ThemeVariant theme, RgbColor expected)
        {
            Assert.True(Application.Current!.TryGetResource("VtAccentDefault", theme, out var brush));
            var color = Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
            Assert.Equal(expected.ToHex(), new RgbColor(color.R, color.G, color.B).ToHex());
        }
    });

    [Theory]
    [InlineData("snappy")]
    [InlineData("smooth")]
    [InlineData("bouncy")]
    public void Spring_presets_match_tokens(string name)
    {
        var spring = name switch
        {
            "snappy" => Springs.Snappy,
            "smooth" => Springs.Smooth,
            _ => Springs.Bouncy,
        };
        var token = Tokens.GetProperty("spring").GetProperty(name);

        Assert.Equal(token.GetProperty("response").GetDouble(), spring.Response);
        Assert.Equal(token.GetProperty("dampingRatio").GetDouble(), spring.DampingRatio);
    }

    [Fact]
    public void Spring_parameters_match_the_figma_prototype()
    {
        // Figma shows stiffness and damping for mass 1 (docs/06-ui-design.md §6).
        Assert.Equal(438.6, Springs.Snappy.Stiffness, 0.1);
        Assert.Equal(36.0, Springs.Snappy.Damping, 0.1);
        Assert.Equal(195.0, Springs.Smooth.Stiffness, 0.1);
        Assert.Equal(27.9, Springs.Smooth.Damping, 0.1);
        Assert.Equal(157.9, Springs.Bouncy.Stiffness, 0.1);
        Assert.Equal(17.6, Springs.Bouncy.Damping, 0.1);
    }

    [Theory]
    [InlineData("snappy", 0.005)]
    [InlineData("smooth", 0.0)]
    [InlineData("bouncy", 0.046)]
    public void Springs_start_at_rest_end_on_target_and_overshoot_as_designed(string name, double overshoot)
    {
        var spring = name switch
        {
            "snappy" => Springs.Snappy,
            "smooth" => Springs.Smooth,
            _ => Springs.Bouncy,
        };
        var samples = Enumerable.Range(0, 1001).Select(i => spring.Ease(i / 1000.0)).ToArray();

        Assert.Equal(0, samples[0]);
        Assert.Equal(1, samples[^1]);
        Assert.Equal(overshoot, samples.Max() - 1, 0.001);

        // No visible jump on the last frame: the curve has settled before progress reaches 1.
        Assert.True(Math.Abs(samples[^2] - 1) <= 0.002);

        // Early motion is fast: a spring covers most of the distance in the first half.
        Assert.True(samples[500] > 0.9);
    }

    [Fact]
    public void Spring_durations_cover_the_settle_time()
    {
        Assert.InRange(Springs.SnappyDuration.TotalMilliseconds, 300, 500);
        Assert.InRange(Springs.SmoothDuration.TotalMilliseconds, 550, 750);
        Assert.InRange(Springs.BouncyDuration.TotalMilliseconds, 650, 950);
        Assert.True(Springs.Bouncy.PositionAt(Springs.BouncyDuration.TotalSeconds) is > 0.999 and < 1.001);
    }

    [Fact]
    public void Overdamped_spring_never_overshoots()
    {
        var spring = new SpringCurve(0.4, 1.5);
        var samples = Enumerable.Range(0, 101).Select(i => spring.Ease(i / 100.0)).ToArray();

        Assert.All(samples, v => Assert.InRange(v, 0, 1));
        Assert.True(samples.Zip(samples.Skip(1)).All(p => p.Second >= p.First));
    }
}
