using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Vintner.Core.Platform;

namespace Vintner.Core.Diagnostics;

/// <summary>Environment facts written to the log at startup and into diagnostics bundles.</summary>
public static class SystemInfo
{
    private static readonly string[] SessionVariables = ["XDG_SESSION_TYPE", "XDG_CURRENT_DESKTOP", "LANG"];

    public static string Version =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
        ?? "unknown";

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

            facts.Add(("Session", string.Join(" / ", SessionVariables.Select(v => $"{v}={Environment.GetEnvironmentVariable(v) ?? "-"}"))));
            facts.Add(("x86-64-v3", Runners.RunnerSources.SupportsX86V3 ? "yes" : "no"));
            facts.Add(("Flatpak", File.Exists("/.flatpak-info") ? "yes" : "no"));
        }

        return facts;
    }

    public static string Format(IAppPaths paths) =>
        string.Join(Environment.NewLine, Collect(paths).Select(f => $"{f.Name}: {f.Value}"));

    private static string? OsRelease(string key)
    {
        var text = Runners.RunnerRecommendation.ReadOsRelease();
        var line = text?.Split('\n').FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal));
        return line?[(key.Length + 1)..].Trim().Trim('"');
    }
}
