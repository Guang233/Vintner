using System.Globalization;
using Vintner.Core.Localization;

namespace Vintner.Services;

/// <summary>
/// The user's preferred languages as reported by the OS. Captured once at startup,
/// before Vintner changes the process culture.
/// </summary>
public static class SystemLanguages
{
    private static readonly Lazy<IReadOnlyList<string>> Cached = new(Detect);

    public static IReadOnlyList<string> Preferences => Cached.Value;

    private static IReadOnlyList<string> Detect()
    {
        if (OperatingSystem.IsLinux())
        {
            var posix = UiLanguage.FromPosixEnvironment(Environment.GetEnvironmentVariable);
            if (posix.Count > 0)
            {
                return posix;
            }
        }

        return [CultureInfo.CurrentUICulture.Name];
    }
}
