using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Vintner.Platform.Windows;

/// <summary>Finds the Steam installation on Windows (docs/modules/07-steam.md §1.2).</summary>
[SupportedOSPlatform("windows")]
internal static class SteamRegistry
{
    public static IReadOnlyList<string> RootCandidates()
    {
        var candidates = new List<string>();
        void Add(RegistryKey hive, string path, string name)
        {
            try
            {
                using var key = hive.OpenSubKey(path);
                if (key?.GetValue(name) is string value && value.Length > 0)
                {
                    candidates.Add(Path.GetFullPath(value.Replace('/', '\\')));
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Not accessible.
            }
        }

        Add(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
        Add(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        Add(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
