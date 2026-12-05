using Vintner.Core.Launching;
using Vintner.Core.Localization;

namespace Vintner.Core.Settings;

/// <summary>
/// Application settings persisted in <c>settings.json</c>. Immutable; use
/// <c>with</c> expressions and <see cref="ISettingsService.UpdateAsync"/> to change.
/// </summary>
public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Culture name of the UI language, or <see cref="UiLanguage.System"/>.</summary>
    public string Language { get; init; } = UiLanguage.System;

    public AppearanceSettings Appearance { get; init; } = new();

    /// <summary>Outermost layer of the launch settings chain (applies to every game).</summary>
    public LaunchSettings Launch { get; init; } = new();

    public LibrarySettings Library { get; init; } = new();
}

public sealed record LibrarySettings
{
    public LibraryViewMode ViewMode { get; init; } = LibraryViewMode.Grid;

    public LibrarySortOrder SortOrder { get; init; } = LibrarySortOrder.LastPlayed;

    public bool ShowHidden { get; init; }
}

public enum LibraryViewMode
{
    Grid,
    List,
}

public enum LibrarySortOrder
{
    Title,
    LastPlayed,
    Playtime,
    Added,
}

public sealed record AppearanceSettings
{
    public ThemeMode Theme { get; init; } = ThemeMode.System;

    public AccentMode Accent { get; init; } = AccentMode.System;

    /// <summary>Hex color (<c>#RRGGBB</c>) used when <see cref="Accent"/> is <see cref="AccentMode.Custom"/>.</summary>
    public string? CustomAccentColor { get; init; }

    public BackgroundStyle Background { get; init; } = BackgroundStyle.GradientSoft;

    /// <summary>Disables background animations and reduces transitions.</summary>
    public bool ReduceMotion { get; init; }
}

public enum ThemeMode
{
    System,
    Light,
    Dark,
}

public enum AccentMode
{
    /// <summary>Follow the operating system accent color, falling back to <see cref="Brand"/>.</summary>
    System,
    Brand,
    Blue,
    Green,
    Red,
    Orange,
    Custom,
}

/// <summary>Mirrors the SukiUI background styles without depending on SukiUI.</summary>
public enum BackgroundStyle
{
    GradientSoft,
    Gradient,
    GradientDarker,
    Flat,
    Bubble,
}
