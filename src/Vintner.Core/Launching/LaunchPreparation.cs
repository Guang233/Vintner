using System.Buffers.Binary;
using Vintner.Core.Localization;
using Vintner.Core.Platform;

namespace Vintner.Core.Launching;

/// <summary>
/// Last steps before a Wine/Proton game starts (docs/modules/05-launch-and-tracking.md §2.5), each
/// found on real games:
/// <list type="bullet">
/// <item>the prefix directory is created: Proton without umu cannot create its lock file otherwise;</item>
/// <item>Enigma Virtual Box executables (common for fan translation patches) run from a copy that
/// Wine keeps at its preferred address (<see cref="PackedExecutable"/>);</item>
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
        foreach (var name in new[] { "STEAM_COMPAT_DATA_PATH", "WINEPREFIX" })
        {
            if (plan.EnvironmentSet.TryGetValue(name, out var directory) && directory.Length > 0)
            {
                Directory.CreateDirectory(directory);
            }
        }

        var command = plan.Command;
        if (PackedExecutable.NeedsFixedCopy(plan.ExecutablePath))
        {
            try
            {
                var copy = PackedExecutable.EnsureFixedCopy(plan.ExecutablePath);
                command = [.. plan.Command.Select(a => string.Equals(a, plan.ExecutablePath, StringComparison.Ordinal) ? copy : a)];
                notes.Add($"Executable: {copy} — Enigma Virtual Box executable; this copy without ASLR keeps Wine from relocating it (the original crashes)");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notes.Add($"Warning:   Enigma Virtual Box executable that Wine relocates, and no fixed copy could be written next to it ({ex.Message}); it will probably crash");
                warnings.Add(LocalizableText.Of("Launch.Warning.PackedExecutable", ("path", plan.ExecutablePath)));
            }
        }

        if (locales is not null && plan.EnvironmentSet.TryGetValue("LC_ALL", out var locale) && !locales.IsAvailable(locale)
            && plan.EnvironmentSet.ContainsKey("PROTONPATH"))
        {
            // umu: pressure-vessel generates missing locales inside the Steam Linux Runtime.
            notes.Add($"Locale:    {locale} is not installed on this system; the Steam Linux Runtime (umu) generates it");
        }
        else if (locales is not null && plan.EnvironmentSet.TryGetValue("LC_ALL", out locale) && !locales.IsAvailable(locale))
        {
            notes.Add($"Warning:   locale {locale} is not installed on this system; Wine falls back to English and the game's text may be garbled");
            warnings.Add(LocalizableText.Of("Launch.Warning.LocaleMissing", ("locale", locale)));
        }

        return (plan with { Command = command, Notes = notes }, warnings);
    }
}

/// <summary>
/// Executables packed with Enigma Virtual Box keep the original's "dynamic base" (ASLR) flag but
/// replace its relocation table with Enigma's own. Wine places such images at another address and
/// the game crashes on its first absolute address (seen with a BGI/Ethornell translation patch:
/// <c>page fault on read access to 00503734</c>). A copy with the flag cleared loads where it expects.
/// </summary>
public static class PackedExecutable
{
    public const string CopySuffix = ".vintner.exe";

    private const ushort DynamicBase = 0x0040;

    /// <summary><c>Game.exe</c> → <c>Game.vintner.exe</c> in the same folder (games find their data next to the executable).</summary>
    public static string CopyPath(string executable) =>
        Path.Combine(Path.GetDirectoryName(executable) ?? string.Empty, Path.GetFileNameWithoutExtension(executable) + CopySuffix);

    public static bool IsFixedCopy(string path) => path.EndsWith(CopySuffix, StringComparison.OrdinalIgnoreCase);

    public static bool NeedsFixedCopy(string executable) =>
        !IsFixedCopy(executable) && Read(executable) is { IsEnigma: true, DllCharacteristics: var flags } && (flags & DynamicBase) != 0;

    /// <summary>Writes (or reuses) the copy without the dynamic base flag; returns its path.</summary>
    public static string EnsureFixedCopy(string executable)
    {
        var source = new FileInfo(executable);
        var copy = new FileInfo(CopyPath(executable));
        if (copy.Exists && copy.Length == source.Length && copy.LastWriteTimeUtc == source.LastWriteTimeUtc
            && Read(copy.FullName) is { } header && (header.DllCharacteristics & DynamicBase) == 0)
        {
            return copy.FullName;
        }

        var temp = copy.FullName + ".tmp";
        File.Copy(source.FullName, temp, overwrite: true);
        try
        {
            var info = Read(temp) ?? throw new IOException("Not a PE file: " + executable);
            using (var stream = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite))
            {
                Span<byte> value = stackalloc byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(value, (ushort)(info.DllCharacteristics & ~DynamicBase));
                stream.Seek(info.DllCharacteristicsOffset, SeekOrigin.Begin);
                stream.Write(value);
            }

            File.SetLastWriteTimeUtc(temp, source.LastWriteTimeUtc);
            File.Move(temp, copy.FullName, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }

        return copy.FullName;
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
