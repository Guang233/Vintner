using System.Buffers.Binary;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Runners;

namespace Vintner.Core.Launching;

/// <summary>
/// Last steps before a Wine/Proton game starts (docs/modules/05-launch-and-tracking.md §2.5), each
/// found on real games:
/// <list type="bullet">
/// <item>the prefix directory is created: Proton without umu cannot create its lock file otherwise;</item>
/// <item>Enigma Virtual Box executables (common for fan translation patches) are kept by Wine at
/// their preferred address (<see cref="PackedExecutable"/>);</item>
/// <item>DLLs a translation patch or plugin loader puts next to the executable are loaded instead
/// of Wine's own (<see cref="GameDlls"/>);</item>
/// <item>fonts that come with the game are installed in the prefix (<see cref="GameFonts"/>);</item>
/// <item>a locale the system does not have is reported: Wine then falls back to English and
/// Japanese/Chinese text turns into mojibake.</item>
/// </list>
/// </summary>
public static class LaunchPreparation
{
    public static (LaunchPlan Plan, IReadOnlyList<LocalizableText> Warnings) Prepare(LaunchPlan plan, ISystemLocales? locales)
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

        var command = plan.Command;
        var executable = PackedExecutable.Original(plan.ExecutablePath);
        if (!string.Equals(executable, plan.ExecutablePath, StringComparison.Ordinal))
        {
            // The game was set to start the copy earlier versions wrote: it starts the original now.
            command = [.. command.Select(a => string.Equals(a, plan.ExecutablePath, StringComparison.Ordinal) ? executable : a)];
        }

        PrepareExecutable(executable, notes, warnings);
        CheckRunnerForPackedFiles(plan.RunnerBuild, executable, notes, warnings);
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

        return (plan with { ExecutablePath = executable, Command = command, Notes = notes, EnvironmentSet = environment }, warnings);
    }

    private static void PrepareExecutable(string executable, List<string> notes, List<LocalizableText> warnings)
    {
        try
        {
            if (PackedExecutable.RemoveLegacyCopy(executable) is { } removed)
            {
                notes.Add($"Removed:   {removed}, the copy earlier versions of Vintner started instead of the game (games that look for files named after their executable failed with it)");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notes.Add($"Warning:   could not remove {PackedExecutable.LegacyCopyPath(executable)}, a copy earlier versions of Vintner wrote ({ex.Message})");
        }

        if (!PackedExecutable.NeedsFix(executable))
        {
            return;
        }

        try
        {
            var backup = PackedExecutable.Fix(executable);
            notes.Add($"Executable: {executable} — Enigma Virtual Box executable; its ASLR flag was cleared so Wine keeps it where it expects (relocated, it crashes). The original is kept as {backup}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notes.Add($"Warning:   Enigma Virtual Box executable that Wine relocates, and it could not be fixed ({ex.Message}); it will probably crash");
            warnings.Add(LocalizableText.Of("Launch.Warning.PackedExecutable", ("path", executable)));
        }
    }

    // Wine 10 hands Enigma's virtual files to the game without their size (Senren Banka's Chinese
    // release reads its scripts from Script.pck this way: GetFileSize fails, the scripts come out
    // empty and the game stops with "Member KAGWindow_config does not exist"). Wine 11 works.
    private static void CheckRunnerForPackedFiles(string? build, string executable, List<string> notes, List<LocalizableText> warnings)
    {
        if (build is null || RunnerVersion.Major(build) is not { } major || major >= PackedExecutable.MinimumWine
            || !PackedExecutable.IsEnigma(executable))
        {
            return;
        }

        notes.Add($"Warning:   Enigma Virtual Box executable {executable} on {build}: Wine before {PackedExecutable.MinimumWine} cannot give the game the size of the files packed with it, so it may report missing files or not start; use Proton {PackedExecutable.MinimumWine} or newer");
        warnings.Add(LocalizableText.Of("Launch.Warning.PackedFilesNeedNewerRunner", ("path", executable), ("runner", build), ("version", PackedExecutable.MinimumWine)));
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

/// <summary>
/// Executables packed with Enigma Virtual Box keep the original's "dynamic base" (ASLR) flag but
/// replace its relocation table with Enigma's own. Wine places such images at another address and
/// the game crashes on its first absolute address (seen with a BGI/Ethornell translation patch,
/// <c>page fault on read access to 00503734</c>, and Senren Banka's Chinese release). Clearing the
/// flag makes Wine load it where it expects; Windows runs it the same way. The executable keeps its
/// name: Kirikiri reads its settings from a file named after it, and Enigma's packed files are found
/// by the same name. The original is kept next to it.
/// </summary>
public static class PackedExecutable
{
    /// <summary>The original, before the flag was cleared: <c>Game.exe.vintner-backup</c>.</summary>
    public const string BackupSuffix = ".vintner-backup";

    /// <summary>Earlier versions started a fixed copy, <c>Game.vintner.exe</c>, next to the original.</summary>
    public const string LegacyCopySuffix = ".vintner.exe";

    private const ushort DynamicBase = 0x0040;

    public static string BackupPath(string executable) => executable + BackupSuffix;

    public static string LegacyCopyPath(string executable) =>
        Path.Combine(Path.GetDirectoryName(executable) ?? string.Empty, Path.GetFileNameWithoutExtension(executable) + LegacyCopySuffix);

    public static bool IsLegacyCopy(string path) => path.EndsWith(LegacyCopySuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The original of a legacy copy (when it is still there), else <paramref name="path"/>.</summary>
    public static string Original(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (IsLegacyCopy(path))
        {
            var original = path[..^LegacyCopySuffix.Length] + ".exe";
            if (File.Exists(original))
            {
                return original;
            }
        }

        return path;
    }

    /// <summary>The Wine (and Proton) version from which Enigma's virtual files read correctly.</summary>
    public const int MinimumWine = 11;

    /// <summary>Whether <paramref name="executable"/> is packed with Enigma Virtual Box.</summary>
    public static bool IsEnigma(string executable) => !IsLegacyCopy(executable) && Read(executable) is { IsEnigma: true };

    public static bool NeedsFix(string executable) =>
        !IsLegacyCopy(executable) && Read(executable) is { IsEnigma: true, DllCharacteristics: var flags } && (flags & DynamicBase) != 0;

    /// <summary>
    /// Keeps the original as <see cref="BackupPath"/> (replacing an older backup: a game update
    /// brings back the flag), then clears the flag in place; returns the backup's path.
    /// </summary>
    public static string Fix(string executable)
    {
        var info = Read(executable) ?? throw new IOException("Not a PE file: " + executable);
        var modified = File.GetLastWriteTimeUtc(executable);
        var backup = BackupPath(executable);
        var temp = backup + ".tmp";
        try
        {
            File.Copy(executable, temp, overwrite: true);
            File.SetLastWriteTimeUtc(temp, modified);
            File.Move(temp, backup, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }

        using (var stream = new FileStream(executable, FileMode.Open, FileAccess.ReadWrite))
        {
            Span<byte> value = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(value, (ushort)(info.DllCharacteristics & ~DynamicBase));
            stream.Seek(info.DllCharacteristicsOffset, SeekOrigin.Begin);
            stream.Write(value);
        }

        File.SetLastWriteTimeUtc(executable, modified);
        return backup;
    }

    /// <summary>Deletes the copy an earlier version wrote next to <paramref name="executable"/>; returns its path, or null.</summary>
    public static string? RemoveLegacyCopy(string executable)
    {
        var copy = LegacyCopyPath(executable);
        if (IsLegacyCopy(executable) || !File.Exists(executable) || !File.Exists(copy))
        {
            return null;
        }

        File.Delete(copy);
        return copy;
    }

    private sealed record PeHeader(bool IsEnigma, ushort DllCharacteristics, long DllCharacteristicsOffset);

    private static PeHeader? Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[4096];
            var length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length < 0x40 || buffer[0] != 'M' || buffer[1] != 'Z')
            {
                return null;
            }

            var pe = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(0x3C));
            if (pe <= 0 || pe + 24 > length || BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(pe)) != 0x00004550)
            {
                return null;
            }

            var sections = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(pe + 6));
            var optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(pe + 20));
            var optional = pe + 24;
            var flagsOffset = optional + 70; // same in PE32 and PE32+
            var table = optional + optionalSize;
            if (flagsOffset + 2 > length || table + (sections * 40) > length)
            {
                return null;
            }

            var enigma = false;
            for (var i = 0; i < sections; i++)
            {
                var name = System.Text.Encoding.ASCII.GetString(buffer, table + (i * 40), 8).TrimEnd('\0');
                enigma |= name.StartsWith(".enigma", StringComparison.Ordinal);
            }

            return new PeHeader(enigma, BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(flagsOffset)), flagsOffset);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
