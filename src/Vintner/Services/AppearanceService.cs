using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using SukiUI;
using SukiUI.Enums;
using SukiUI.Models;
using Vintner.Core.Appearance;
using Vintner.Core.Localization;
using Vintner.Core.Settings;
using Vintner.Localization;

namespace Vintner.Services;

/// <summary>
/// Applies language, base theme and accent color from settings, and follows the
/// OS accent color when <see cref="AccentMode.System"/> is selected
/// (docs/06-ui-design.md §2.2).
/// </summary>
public sealed partial class AppearanceService(ISettingsService settings, ILogger<AppearanceService> logger) : IDisposable
{
    private const string CustomThemeName = "Vintner";

    private readonly ILogger<AppearanceService> _logger = logger;
    private IPlatformSettings? _platformSettings;

    public void Initialize()
    {
        _platformSettings = Application.Current?.PlatformSettings;
        if (_platformSettings is not null)
        {
            _platformSettings.ColorValuesChanged += OnPlatformColorsChanged;
        }

        if (Application.Current is { } app)
        {
            app.ActualThemeVariantChanged += OnActualThemeVariantChanged;
        }

        settings.Changed += OnSettingsChanged;
        Apply(settings.Current);
    }

    public void Dispose()
    {
        settings.Changed -= OnSettingsChanged;
        if (Application.Current is { } app)
        {
            app.ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        }

        if (_platformSettings is not null)
        {
            _platformSettings.ColorValuesChanged -= OnPlatformColorsChanged;
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        var actual = Application.Current?.ActualThemeVariant;
        var suki = SukiTheme.GetInstance().ActiveBaseTheme;
        LogActualThemeChanged(actual, suki);

        // SukiUI follows the OS light/dark preference when the platform reports it
        // (e.g. via the XDG desktop portal shortly after startup). An explicit user
        // choice must win, so re-apply it whenever the variant drifts away.
        var desired = ToVariant(settings.Current.Appearance.Theme);
        if (desired != ThemeVariant.Default && suki != desired)
        {
            Dispatcher.UIThread.Post(() => SukiTheme.GetInstance().ChangeBaseTheme(desired));
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings e) => Dispatcher.UIThread.Post(() => Apply(e));

    private void OnPlatformColorsChanged(object? sender, PlatformColorValues e)
    {
        if (settings.Current.Appearance.Accent == AccentMode.System)
        {
            Dispatcher.UIThread.Post(() => ApplyAccent(settings.Current.Appearance));
        }
    }

    private void Apply(AppSettings current)
    {
        Localizer.Instance.SetCulture(UiLanguage.ResolveSetting(current.Language, () => SystemLanguages.Preferences));

        var theme = SukiTheme.GetInstance();
        theme.ChangeBaseTheme(ToVariant(current.Appearance.Theme));
        Animation.Motion.Reduced = current.Appearance.ReduceMotion;

        LogBaseTheme(current.Appearance.Theme, theme.ActiveBaseTheme, Application.Current?.ActualThemeVariant);
        ApplyAccent(current.Appearance);
    }

    private void ApplyAccent(AppearanceSettings appearance)
    {
        var theme = SukiTheme.GetInstance();
        SukiColor? named = appearance.Accent switch
        {
            AccentMode.Blue => SukiColor.Blue,
            AccentMode.Green => SukiColor.Green,
            AccentMode.Red => SukiColor.Red,
            AccentMode.Orange => SukiColor.Orange,
            _ => null,
        };
        if (named is { } color)
        {
            theme.ChangeColorTheme(color);
            var primaryColor = theme.ActiveColorTheme?.Primary ?? ToColor(AccentPalette.Brand);
            var namedSource = new RgbColor(primaryColor.R, primaryColor.G, primaryColor.B);
            ApplyAccentTokens(namedSource);
            var namedHex = namedSource.ToHex();
            LogAccentApplied(appearance.Accent, namedHex);
            return;
        }

        var source = appearance.Accent switch
        {
            AccentMode.System => GetSystemAccent() ?? AccentPalette.Brand,
            AccentMode.Custom when RgbColor.TryParseHex(appearance.CustomAccentColor, out var custom) => custom,
            _ => AccentPalette.Brand,
        };

        var primary = AccentPalette.Normalize(source);
        var secondary = AccentPalette.DeriveSecondary(primary);
        var colorTheme = new SukiColorTheme(CustomThemeName, ToColor(primary), ToColor(secondary));

        var existing = theme.ColorThemes.FirstOrDefault(t => t.DisplayName == CustomThemeName && t.Primary == colorTheme.Primary);
        if (existing is null)
        {
            theme.AddColorTheme(colorTheme);
            existing = colorTheme;
        }

        theme.ChangeColorTheme(existing);
        ApplyAccentTokens(source);
        var hex = source.ToHex();
        LogAccentApplied(appearance.Accent, hex);
    }

    /// <summary>
    /// Replaces the accent-dependent design tokens (Themes/Tokens.axaml) of both themes
    /// with a ramp in the hue of <paramref name="source"/> (docs/06-ui-design.md §2.2).
    /// </summary>
    private static void ApplyAccentTokens(RgbColor source)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        var ramp = AccentPalette.CreateRamp(source);
        foreach (var (variant, dark) in new[] { (ThemeVariant.Light, false), (ThemeVariant.Dark, true) })
        {
            var resources = new ResourceDictionary();
            foreach (var token in AccentPalette.CreateTokens(ramp, dark))
            {
                var key = TokenKey(token.Name);
                var value = Color.FromArgb(token.Alpha, token.Color.R, token.Color.G, token.Color.B);
                resources[key + "Color"] = value;
                resources[key] = new SolidColorBrush(value);
            }

            // Shadows drawn in the accent follow it too (design/tokens.json "focus-halo", "field-focus").
            if (resources.TryGetValue("VtEffectFocusGlowColor", out var glowValue) && glowValue is Color glow)
            {
                resources["VtShadowFocusHalo"] = new BoxShadows(new BoxShadow { Spread = 4, Color = glow });
                resources["VtShadowFieldFocus"] = new BoxShadows(
                    new BoxShadow { Spread = 2, Color = glow },
                    [new BoxShadow { OffsetY = 4, Blur = 14, Color = glow }]);
            }

            // Own theme dictionaries take precedence over the merged Tokens.axaml.
            app.Resources.ThemeDictionaries[variant] = resources;
        }
    }

    /// <summary>"accent/subtle-hover" becomes "VtAccentSubtleHover", as in design/generate-tokens.cs.</summary>
    internal static string TokenKey(string name) =>
        "Vt" + string.Concat(name.Split('/', '-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    private RgbColor? GetSystemAccent()
    {
        var accent = _platformSettings?.GetColorValues().AccentColor1;
        if (accent is not { A: > 0 } color)
        {
            return null;
        }

        return new RgbColor(color.R, color.G, color.B);
    }

    private static ThemeVariant ToVariant(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => ThemeVariant.Light,
        ThemeMode.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    private static Color ToColor(RgbColor color) => Color.FromRgb(color.R, color.G, color.B);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Application theme variant changed: actual={Actual}, suki={SukiTheme}")]
    private partial void LogActualThemeChanged(ThemeVariant? actual, ThemeVariant sukiTheme);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Base theme applied ({Mode}): Suki={SukiTheme}, actual={Actual}")]
    private partial void LogBaseTheme(ThemeMode mode, ThemeVariant sukiTheme, ThemeVariant? actual);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Accent color applied ({Mode}): {Color}")]
    private partial void LogAccentApplied(AccentMode mode, string color);
}
