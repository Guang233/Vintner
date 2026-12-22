using Vintner.Core.Localization;
using Vintner.Core.Platform;

namespace Vintner.Core.Launching;

/// <summary>
/// Last steps before a Wine/Proton game starts (docs/modules/05-launch-and-tracking.md §2.5), each
/// found on real games:
/// <list type="bullet">
/// <item>the prefix directory is created: Proton without umu cannot create its lock file otherwise;</item>
/// <item>DLLs a translation patch or plugin loader puts next to the executable are loaded instead
/// of Wine's own (<see cref="GameDlls"/>);</item>
/// <item>fonts that come with the game are installed in the prefix (<see cref="GameFonts"/>);</item>
/// <item>a locale the system does not have is reported: Wine then falls back to English and
/// Japanese/Chinese text turns into mojibake;</item>
/// <item>a game that cannot handle the characters of its folder starts through a link
/// (<see cref="PathAlias"/>), when its settings ask for that.</item>
/// </list>
/// </summary>
public static class LaunchPreparation
{
    public static (LaunchPlan Plan, IReadOnlyList<LocalizableText> Warnings) Prepare(LaunchPlan plan, ISystemLocales? locales, string? aliasRoot = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.UsesRunner)
        {
            return (plan, []);
        }

        var notes = new List<string>(plan.Notes);
        var warnings = new List<LocalizableText>();
        var environment = new Dictionary<string, string>(plan.EnvironmentSet, StringComparer.Ordinal);
        foreach (var name in new[] { "STEAM_COMPAT_DATA_PATH", "WINEPREFIX" })
        {
            if (environment.TryGetValue(name, out var directory) && directory.Length > 0)
            {
                Directory.CreateDirectory(directory);
            }
        }

        var executable = plan.ExecutablePath;
        AddDllOverrides(executable, environment, notes);
        InstallFonts(plan with { EnvironmentSet = environment }, executable, notes);

        if (locales is not null && environment.TryGetValue("LC_ALL", out var locale) && !locales.IsAvailable(locale)
            && environment.ContainsKey("PROTONPATH"))
        {
            // umu: pressure-vessel generates missing locales inside the Steam Linux Runtime.
            notes.Add($"Locale:    {locale} is not installed on this system; the Steam Linux Runtime (umu) generates it");
        }
        else if (locales is not null && environment.TryGetValue("LC_ALL", out locale) && !locales.IsAvailable(locale))
        {
            notes.Add($"Warning:   locale {locale} is not installed on this system; Wine falls back to English and the game's text may be garbled");
            warnings.Add(LocalizableText.Of("Launch.Warning.LocaleMissing", ("locale", locale)));
        }

        plan = plan with { Notes = notes, EnvironmentSet = environment };
        if (plan.AsciiPath && aliasRoot is not null && PathAlias.IsNeeded(plan.ExecutablePath))
        {
            plan = PathAlias.Apply(plan, aliasRoot)
                   ?? plan with { Notes = [.. notes, $"Warning:   no path without special characters is possible (links would be in {aliasRoot}); started from its folder"] };
        }

        return (plan, warnings);
    }

    private static void AddDllOverrides(string executable, Dictionary<string, string> environment, List<string> notes)
    {
        var dlls = GameDlls.Find(Path.GetDirectoryName(executable) ?? string.Empty);
        environment.TryGetValue(GameDlls.Variable, out var current);
        var merged = GameDlls.Merge(current, dlls);
        if (merged is null)
        {
            return;
        }

        environment[GameDlls.Variable] = merged;
        notes.Add($"DLLs:      the game's own {string.Join(", ", dlls.Select(d => d + ".dll"))} loaded instead of Wine's ({GameDlls.Variable}={merged}): translation patches and plugin loaders hook in this way");
    }

    private static void InstallFonts(LaunchPlan plan, string executable, List<string> notes)
    {
        var fonts = GameFonts.Find(Path.GetDirectoryName(executable) ?? plan.WorkingDirectory);
        if (fonts.Count > 0 && !plan.InstallGameFonts)
        {
            notes.Add($"Fonts:     the game comes with {string.Join(", ", fonts.Select(Path.GetFileName))}; not installed, switched off in its settings");
            return;
        }

        if (fonts.Count == 0 || GameLogFiles.WinePrefix(plan) is not { } prefix)
        {
            return;
        }

        var windows = Path.Combine(prefix, "drive_c", "windows");
        if (!Directory.Exists(windows))
        {
            notes.Add($"Fonts:     the game comes with {string.Join(", ", fonts.Select(Path.GetFileName))}; the prefix is not set up yet, they are installed on the next start");
            return;
        }

        try
        {
            var installed = GameFonts.Install(fonts, Path.Combine(windows, "Fonts"));
            notes.Add(installed.Count > 0
                ? $"Fonts:     installed {string.Join(", ", installed)} from the game folder in the prefix (translation patches draw with their own font; without it the text is garbled)"
                : $"Fonts:     the game's {string.Join(", ", fonts.Select(Path.GetFileName))} already in the prefix");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notes.Add($"Warning:   could not install the game's fonts in the prefix ({ex.Message}); its text may be garbled");
        }
    }
}
