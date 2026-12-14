using System.Diagnostics;
using System.Runtime.Versioning;
using Vintner.Core.Platform;

namespace Vintner.Platform.Linux.Locales;

/// <summary>
/// The locales glibc has (<c>locale -a</c>, read once). Names are compared without case and with
/// <c>UTF-8</c> = <c>utf8</c>. When the list cannot be read every locale counts as available.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class SystemLocales : ISystemLocales
{
    private readonly Lazy<HashSet<string>?> _available = new(Load);

    public bool IsAvailable(string locale)
    {
        ArgumentNullException.ThrowIfNull(locale);
        var normalized = Normalize(locale);
        return normalized is "c" or "posix" or "c.utf8" || _available.Value is not { } set || set.Contains(normalized);
    }

    public static string Normalize(string locale) =>
        locale.Trim().ToLowerInvariant().Replace("utf-8", "utf8", StringComparison.Ordinal);

    private static HashSet<string>? Load()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("locale", "-a")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            var set = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Normalize)
                .ToHashSet(StringComparer.Ordinal);
            return set.Count == 0 ? null : set;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
