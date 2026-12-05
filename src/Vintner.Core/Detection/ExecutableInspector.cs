namespace Vintner.Core.Detection;

public enum ExecutableKind
{
    Unknown,

    /// <summary>Windows PE executable (.exe).</summary>
    WindowsPe,

    /// <summary>Windows Installer package (.msi).</summary>
    WindowsInstaller,

    /// <summary>Windows batch script (.bat/.cmd).</summary>
    WindowsBatch,

    /// <summary>Windows shortcut (.lnk).</summary>
    WindowsShortcut,

    /// <summary>Linux ELF binary.</summary>
    Elf,

    /// <summary>AppImage (ELF with AppImage magic).</summary>
    AppImage,

    /// <summary>Script with a shebang line.</summary>
    Script,
}

public enum PeSubsystem
{
    Unknown = 0,
    Gui = 2,
    Console = 3,
}

public sealed record ExecutableInfo(ExecutableKind Kind, bool? Is64Bit = null, PeSubsystem Subsystem = PeSubsystem.Unknown)
{
    public static ExecutableInfo Unknown { get; } = new(ExecutableKind.Unknown);

    public bool IsWindows => Kind is ExecutableKind.WindowsPe or ExecutableKind.WindowsInstaller
        or ExecutableKind.WindowsBatch or ExecutableKind.WindowsShortcut;

    public bool IsLinuxNative => Kind is ExecutableKind.Elf or ExecutableKind.AppImage or ExecutableKind.Script;
}

/// <summary>
/// Identifies executables by content rather than extension (docs/modules/01-library.md §2.2).
/// </summary>
public static class ExecutableInspector
{
    private const int HeaderSize = 4096;

    public static ExecutableInfo Inspect(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.None);
            return Inspect(stream, Path.GetExtension(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ExecutableInfo.Unknown;
        }
    }

    public static ExecutableInfo Inspect(Stream stream, string extension)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[HeaderSize];
        var read = ReadAtLeast(stream, header);
        var span = header.AsSpan(0, read);

        if (extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            return new ExecutableInfo(ExecutableKind.WindowsBatch);
        }

        if (span.Length >= 4 && span[0] == 0x4C && span[1] == 0 && span[2] == 0 && span[3] == 0)
        {
            return new ExecutableInfo(ExecutableKind.WindowsShortcut);
        }

        if (span.Length >= 8 && span[..8].SequenceEqual(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }))
        {
            // OLE compound document; only .msi files are treated as installers.
            return extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
                ? new ExecutableInfo(ExecutableKind.WindowsInstaller)
                : ExecutableInfo.Unknown;
        }

        if (span.Length >= 4 && span[0] == 0x7F && span[1] == (byte)'E' && span[2] == (byte)'L' && span[3] == (byte)'F')
        {
            var is64 = span.Length > 4 ? span[4] == 2 : (bool?)null;
            var isAppImage = span.Length >= 11 && span[8] == (byte)'A' && span[9] == (byte)'I' && span[10] is 1 or 2;
            return new ExecutableInfo(isAppImage ? ExecutableKind.AppImage : ExecutableKind.Elf, is64);
        }

        if (span.Length >= 2 && span[0] == (byte)'#' && span[1] == (byte)'!')
        {
            return new ExecutableInfo(ExecutableKind.Script);
        }

        if (span.Length >= 64 && span[0] == (byte)'M' && span[1] == (byte)'Z')
        {
            return InspectPe(stream, header, read);
        }

        return ExecutableInfo.Unknown;
    }

    private static ExecutableInfo InspectPe(Stream stream, byte[] header, int read)
    {
        var peOffset = BitConverter.ToInt32(header, 0x3C);
        if (peOffset <= 0 || peOffset > 16 * 1024 * 1024)
        {
            return ExecutableInfo.Unknown;
        }

        // COFF header (20 bytes) + optional header up to the Subsystem field (offset 68, 2 bytes).
        const int needed = 4 + 20 + 70;
        byte[] pe;
        if (peOffset + needed <= read)
        {
            pe = header.AsSpan(peOffset, needed).ToArray();
        }
        else if (stream.CanSeek)
        {
            stream.Seek(peOffset, SeekOrigin.Begin);
            pe = new byte[needed];
            if (ReadAtLeast(stream, pe) < needed)
            {
                return ExecutableInfo.Unknown;
            }
        }
        else
        {
            return ExecutableInfo.Unknown;
        }

        if (pe[0] != (byte)'P' || pe[1] != (byte)'E' || pe[2] != 0 || pe[3] != 0)
        {
            return ExecutableInfo.Unknown;
        }

        var machine = BitConverter.ToUInt16(pe, 4);
        var magic = BitConverter.ToUInt16(pe, 24);
        var subsystem = BitConverter.ToUInt16(pe, 24 + 68);
        bool? is64 = magic switch
        {
            0x20B => true,
            0x10B => false,
            _ => machine is 0x8664 or 0xAA64 ? true : null,
        };

        return new ExecutableInfo(
            ExecutableKind.WindowsPe,
            is64,
            subsystem switch
            {
                2 => PeSubsystem.Gui,
                3 => PeSubsystem.Console,
                _ => PeSubsystem.Unknown,
            });
    }

    private static int ReadAtLeast(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = stream.Read(buffer, total, buffer.Length - total);
            if (n == 0)
            {
                break;
            }

            total += n;
        }

        return total;
    }
}
