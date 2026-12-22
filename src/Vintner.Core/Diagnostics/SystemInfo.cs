using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Vintner.Core.Platform;

namespace Vintner.Core.Diagnostics;

/// <summary>Environment facts written to the log at startup and into diagnostics bundles.</summary>
public static class SystemInfo
{
    private static readonly string[] SessionVariables = ["XDG_SESSION_TYPE", "XDG_CURRENT_DESKTOP", "LANG"];

    public static string Version => Assembly.GetEntryAssembly() is { } entry ? VersionOf(entry) : "unknown";

    /// <summary>E.g. <c>0.1.0+859e309…</c>, with the commit it was built from.</summary>
    public static string VersionOf(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
    }

    public static IReadOnlyList<(string Name, string Value)> Collect(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var facts = new List<(string, string)>
        {
            ("Vintner", Version),
            ("OS", RuntimeInformation.OSDescription),
            ("Architecture", RuntimeInformation.OSArchitecture.ToString()),
            (".NET", RuntimeInformation.FrameworkDescription),
            ("Culture", CultureInfo.CurrentCulture.Name + " / UI " + CultureInfo.CurrentUICulture.Name),
            ("Time zone", TimeZoneInfo.Local.Id),
            ("Data", paths.DataDirectory),
            ("Config", paths.ConfigDirectory),
            ("Logs", paths.LogsDirectory),
        };

        if (OperatingSystem.IsLinux())
        {
            if (OsRelease("PRETTY_NAME") is { } distro)
            {
                facts.Insert(2, ("Distribution", distro));
            }

            facts.Add(("Session", string.Join(", ", SessionVariables.Select(v => $"{v}={Environment.GetEnvironmentVariable(v) ?? "-"}"))));
            facts.Add(("x86-64-v3", Runners.RunnerSources.SupportsX86V3 ? "yes" : "no"));
            facts.Add(("Flatpak", File.Exists("/.flatpak-info") ? "yes" : "no"));
            facts.Add(("AppImage", Platform.LauncherCommand.AppImage ?? "no"));
        }

        return facts;
    }

    /// <summary>
    /// One line for the log and crash reports, e.g.
    /// <c>Vintner 0.1.0 (859e309), Arch Linux, X64, .NET 11.0.0, zh-TW, Asia/Taipei, wayland on niri, x86-64-v3</c>.
    /// </summary>
    public static string Summary()
    {
        var version = Version;
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            var hash = version[(plus + 1)..];
            version = $"{version[..plus]} ({hash[..Math.Min(7, hash.Length)]})";
        }

        var parts = new List<string>
        {
            "Vintner " + version,
            OperatingSystem.IsLinux() ? OsRelease("PRETTY_NAME") ?? RuntimeInformation.OSDescription : RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.FrameworkDescription,
            CultureInfo.CurrentUICulture.Name,
            TimeZoneInfo.Local.Id,
        };
        if (OperatingSystem.IsLinux())
        {
            parts.Add($"{Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "-"} on {Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "-"}");
            if (Runners.RunnerSources.SupportsX86V3)
            {
                parts.Add("x86-64-v3");
            }

            if (File.Exists("/.flatpak-info"))
            {
                parts.Add("Flatpak");
            }

            if (Platform.LauncherCommand.AppImage is not null)
            {
                parts.Add("AppImage");
            }
        }

        return string.Join(", ", parts);
    }

    public static string Format(IAppPaths paths) =>
        string.Join(Environment.NewLine, Collect(paths).Select(f => $"{f.Name}: {f.Value}"));

    private static string? OsRelease(string key)
    {
        var text = Runners.RunnerRecommendation.ReadOsRelease();
        var line = text?.Split('\n').FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal));
        return line?[(key.Length + 1)..]?.Trim().Trim('"');
    }
}
