using System.Globalization;

namespace Vintner.Core.Localization;

/// <summary>
/// UI language selection and resolution (see docs/modules/09-i18n.md §1).
/// </summary>
public static class UiLanguage
{
    /// <summary>Value stored in settings meaning "follow the system language".</summary>
    public const string System = "system";

    /// <summary>Source language and final fallback.</summary>
    public const string Fallback = "en";

    /// <summary>Languages that ship with translations, as culture names.</summary>
    public static IReadOnlyList<string> Supported { get; } = ["en", "zh-Hans", "ja"];

    /// <summary>
    /// Reads the preferred language list from POSIX locale environment variables
    /// in priority order: LANGUAGE (colon separated), LC_ALL, LC_MESSAGES, LANG.
    /// </summary>
    public static IReadOnlyList<string> FromPosixEnvironment(Func<string, string?> getEnvironmentVariable)
    {
        var result = new List<string>();

        // LANGUAGE is only honored when the locale is not "C"/"POSIX" (glibc behavior),
        // but treating it as a preference list is the common desktop expectation.
        var language = getEnvironmentVariable("LANGUAGE");
        if (!string.IsNullOrWhiteSpace(language))
        {
            result.AddRange(language.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        foreach (var name in new[] { "LC_ALL", "LC_MESSAGES", "LANG" })
        {
            var value = getEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                result.Add(value);
                break;
            }
        }

        return result
            .Select(NormalizePosixLocale)
            .Where(l => l is not null)
            .Select(l => l!)
            .ToList();
    }

    /// <summary>
    /// Converts a POSIX locale such as <c>zh_CN.UTF-8</c> or <c>ja_JP@euro</c> into a
    /// BCP-47 like name (<c>zh-CN</c>, <c>ja-JP</c>). Returns null for C/POSIX locales.
    /// </summary>
    public static string? NormalizePosixLocale(string value)
    {
        var s = value.Trim();
        var at = s.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0)
        {
            s = s[..at];
        }

        var dot = s.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            s = s[..dot];
        }

        if (s.Length == 0 || s is "C" or "POSIX")
        {
            return null;
        }

        return s.Replace('_', '-');
    }

    /// <summary>
    /// Picks the best supported language for an ordered list of preferences.
    /// Chinese is mapped by script: Traditional regions (TW/HK/MO) and Hant use
    /// zh-Hant when available and otherwise fall back to zh-Hans.
    /// </summary>
    public static string Resolve(IEnumerable<string> preferences)
    {
        foreach (var preference in preferences)
        {
            var match = Match(preference);
            if (match is not null)
            {
                return match;
            }
        }

        return Fallback;
    }

    /// <summary>
    /// Resolves the language to use given the stored setting value.
    /// </summary>
    public static string ResolveSetting(string? setting, Func<IReadOnlyList<string>> systemPreferences)
    {
        if (!string.IsNullOrWhiteSpace(setting) && !string.Equals(setting, System, StringComparison.OrdinalIgnoreCase))
        {
            return Match(setting) ?? Fallback;
        }

        return Resolve(systemPreferences());
    }

    private static string? Match(string preference)
    {
        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(preference);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }

        foreach (var supported in Supported)
        {
            if (string.Equals(culture.Name, supported, StringComparison.OrdinalIgnoreCase))
            {
                return supported;
            }
        }

        var language = culture.TwoLetterISOLanguageName;
        if (language == "zh")
        {
            // Fallback chain zh-Hant-TW → zh-Hant → zh (Simplified) → en (docs/modules/09-i18n.md §1).
            return IsTraditionalChinese(culture) && Supported.Contains("zh-Hant") ? "zh-Hant" : "zh-Hans";
        }

        return Supported.FirstOrDefault(s =>
            string.Equals(CultureInfo.GetCultureInfo(s).TwoLetterISOLanguageName, language, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsTraditionalChinese(CultureInfo culture)
    {
        var name = culture.Name;
        return name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase);
    }
}
