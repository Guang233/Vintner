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

    public RunnerSettings Runners { get; init; } = new();

    public PrefixSettings Prefixes { get; init; } = new();

    public SaveSettings Saves { get; init; } = new();

    public NetworkSettings Network { get; init; } = new();

    public MetadataSettings Metadata { get; init; } = new();

    public SteamSettings Steam { get; init; } = new();

    public FontSettings Fonts { get; init; } = new();

    public InstallSettings Install { get; init; } = new();

    public LocaleEmulatorSettings LocaleEmulator { get; init; } = new();

    public DiagnosticsSettings Diagnostics { get; init; } = new();

    public TraySettings Tray { get; init; } = new();

    public UpdateSettings Updates { get; init; } = new();

    /// <summary>The first-run wizard was finished or skipped.</summary>
    public bool OnboardingCompleted { get; init; }
}

/// <summary>Looking for newer versions of Vintner itself.</summary>
public sealed record UpdateSettings
{
    public bool CheckAutomatically { get; init; } = true;

    public DateTimeOffset? LastCheckedAt { get; init; }

    /// <summary>The tag of the last version a notification was shown for; each is announced once.</summary>
    public string? NotifiedVersion { get; init; }
}

/// <summary>The tray icon and running in the background.</summary>
public sealed record TraySettings
{
    /// <summary>
    /// Closing the window keeps Vintner running in the tray (tracking play time, finishing
    /// downloads) instead of quitting. Only while the desktop has a tray.
    /// </summary>
    public bool CloseToTray { get; init; } = true;

    /// <summary>
    /// The first close asked what closing should do (keep in the tray or quit); it is not asked
    /// again. Choosing in the settings counts as an answer too.
    /// </summary>
    public bool CloseAsked { get; init; }
}

/// <summary>Fonts for Galgame templates; null picks automatically.</summary>
public sealed record FontSettings
{
    public Fonts.FontChoice? JapaneseSans { get; init; }

    public Fonts.FontChoice? JapaneseSerif { get; init; }

    public Fonts.FontChoice? Chinese { get; init; }

    /// <summary>Apply the Galgame template automatically to new Windows games that look like visual novels.</summary>
    public bool AutoGalgameTemplate { get; init; } = true;

    /// <summary>
    /// The template visual novels get (built-in or the user's own); null picks Galgame (Japanese)
    /// or Galgame (Chinese) from the title.
    /// </summary>
    public string? GalgameTemplateId { get; init; }
}

/// <summary>Installation and archive import.</summary>
public sealed record InstallSettings
{
    /// <summary>Where archives are extracted and games installed by default; null uses <c>~/Games</c>.</summary>
    public string? GamesDirectory { get; init; }

    public bool DeleteArchiveAfterExtract { get; init; }
}

/// <summary>Locale Emulator on Windows.</summary>
public sealed record LocaleEmulatorSettings
{
    /// <summary>Path to <c>LEProc.exe</c>.</summary>
    public string? Path { get; init; }
}

/// <summary>Steam integration.</summary>
public sealed record SteamSettings
{
    /// <summary>Re-scan Steam when Vintner starts (installed state, new games, play time).</summary>
    public bool SyncOnStartup { get; init; } = true;

    /// <summary>Add newly installed Steam games automatically.</summary>
    public bool AutoImportNew { get; init; }

    /// <summary>Default play time source for Steam games (never <see cref="Games.PlaytimeMode.Inherit"/>).</summary>
    public Games.PlaytimeMode PlaytimeMode { get; init; } = Games.PlaytimeMode.Both;

    /// <summary>Additional Steam root chosen by the user.</summary>
    public string? CustomRoot { get; init; }
}

public sealed record MetadataSettings
{
    /// <summary>Look up metadata when a game is added.</summary>
    public bool AutoFetch { get; init; } = true;

    /// <summary>Adopt confident matches without asking.</summary>
    public bool AutoAdopt { get; init; } = true;

    public TitleLanguage TitleLanguage { get; init; } = TitleLanguage.Interface;

    public NsfwMode Nsfw { get; init; } = NsfwMode.Blur;
}

public enum TitleLanguage
{
    /// <summary>The official title in the interface language when one exists, else the original.</summary>
    Interface,

    /// <summary>Always the original-language title.</summary>
    Original,
}

/// <summary>How adult images are shown.</summary>
public enum NsfwMode
{
    Show,
    Blur,
    Hide,
}

public sealed record RunnerSettings
{
    /// <summary>Stored <see cref="Runners.RunnerRef"/> of the global default runner; null picks automatically.</summary>
    public string? DefaultRunner { get; init; }

    /// <summary>Run Proton through umu-launcher (Steam Linux Runtime) when available.</summary>
    public bool UseUmu { get; init; } = true;

    /// <summary>Runner directories added by the user.</summary>
    public IReadOnlyList<string> CustomPaths { get; init; } = [];

    /// <summary>Where downloads go; null for the data directory.</summary>
    public string? Directory { get; init; }

    /// <summary>Folders used before, which may still hold runners.</summary>
    public IReadOnlyList<string> PastDirectories { get; init; } = [];

    /// <summary>Look for newer builds of installed runners daily. Nothing is installed automatically.</summary>
    public bool CheckUpdates { get; init; } = true;

    /// <summary>Newer builds the user was already told about.</summary>
    public IReadOnlyList<string> AnnouncedUpdates { get; init; } = [];

    public bool Equals(RunnerSettings? other) =>
        other is not null && DefaultRunner == other.DefaultRunner && UseUmu == other.UseUmu && CheckUpdates == other.CheckUpdates
        && Directory == other.Directory && PastDirectories.SequenceEqual(other.PastDirectories, StringComparer.Ordinal)
        && AnnouncedUpdates.SequenceEqual(other.AnnouncedUpdates, StringComparer.Ordinal)
        && CustomPaths.SequenceEqual(other.CustomPaths, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(DefaultRunner, UseUmu, CheckUpdates, CustomPaths.Count, AnnouncedUpdates.Count, Directory);
}

public sealed record PrefixSettings
{
    /// <summary>Where new prefixes are created; null for the data directory.</summary>
    public string? Directory { get; init; }

    /// <summary>Folders used before, which may still hold prefixes.</summary>
    public IReadOnlyList<string> PastDirectories { get; init; } = [];

    public bool Equals(PrefixSettings? other) =>
        other is not null && Directory == other.Directory && PastDirectories.SequenceEqual(other.PastDirectories, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Directory, PastDirectories.Count);
}

/// <summary>Save data backups.</summary>
public sealed record SaveSettings
{
    /// <summary>Back up the confirmed locations after playing, when something changed.</summary>
    public bool AutoBackup { get; init; } = true;

    /// <summary>Automatic backups kept per game; the user's own do not count.</summary>
    public int KeepAutomatic { get; init; } = 10;
}

public sealed record NetworkSettings
{
    /// <summary>
    /// Optional personal GitHub token to raise the API rate limit. Supplied by the user;
    /// Vintner ships no credentials.
    /// </summary>
    public string? GitHubToken { get; init; }

    public Net.ProxyMode Proxy { get; init; } = Net.ProxyMode.System;

    /// <summary><c>host:port</c> or <c>scheme://host:port</c>, used in <see cref="Net.ProxyMode.Custom"/>.</summary>
    public string? ProxyAddress { get; init; }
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

    /// <summary>Replaces spring motion (stretching, bouncing, pulsing) with short fades.</summary>
    public bool ReduceMotion { get; init; }

    /// <summary>The sidebar shows icons only (the user's choice; narrow windows collapse it anyway).</summary>
    public bool SidebarCollapsed { get; init; }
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

/// <summary>Logging.</summary>
public sealed record DiagnosticsSettings
{
    /// <summary>Debug-level application log, for troubleshooting.</summary>
    public bool VerboseLogging { get; init; }

    /// <summary>Per-tag levels in logcat syntax (<c>Launching:V Steam:D</c>), applied after <see cref="VerboseLogging"/>.</summary>
    public string? LogTags { get; init; }
}
