using System.Buffers.Binary;
using System.Text;

namespace Vintner.Core.Installation;

/// <summary>The parts of a Windows shortcut (<c>.lnk</c>) needed to launch its target.</summary>
public sealed record ShellLink(string? TargetPath, string? Arguments, string? WorkingDirectory, string? Name, string? RelativePath);

/// <summary>
/// Reads Windows shortcuts (MS-SHLLINK): the target from LinkInfo (Unicode when present),
/// otherwise from the relative path and working directory, plus the arguments.
/// </summary>
public static class ShellLinkReader
{
    private const uint HasLinkTargetIdList = 0x1;
    private const uint HasLinkInfo = 0x2;
    private const uint HasName = 0x4;
    private const uint HasRelativePath = 0x8;
    private const uint HasWorkingDir = 0x10;
    private const uint HasArguments = 0x20;
    private const uint HasIconLocation = 0x40;
    private const uint IsUnicode = 0x80;

    public static ShellLink? TryRead(string path, Encoding? ansi = null)
    {
        try
        {
            return Read(File.ReadAllBytes(path), ansi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <param name="data">The file content.</param>
    /// <param name="ansi">Code page of non-Unicode strings (defaults to Shift-JIS, then Latin-1 on invalid bytes).</param>
    /// <exception cref="InvalidDataException">Not a shortcut.</exception>
    public static ShellLink Read(byte[] data, Encoding? ansi = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var span = data.AsSpan();
        if (data.Length < 76 || BinaryPrimitives.ReadUInt32LittleEndian(span) != 0x4C)
        {
            throw new InvalidDataException("Not a shell link.");
        }

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(span[20..]);
        var position = 76;
        if ((flags & HasLinkTargetIdList) != 0)
        {
            position += 2 + BinaryPrimitives.ReadUInt16LittleEndian(span[position..]);
        }

        string? target = null;
        if ((flags & HasLinkInfo) != 0)
        {
            var info = span[position..];
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(info);
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(info[4..]);
            var infoFlags = BinaryPrimitives.ReadUInt32LittleEndian(info[8..]);
            if ((infoFlags & 0x1) != 0)
            {
                var basePath = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[16..]);
                var suffix = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[24..]);
                if (headerSize >= 0x24)
                {
                    var unicodeBase = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[28..]);
                    var unicodeSuffix = (int)BinaryPrimitives.ReadUInt32LittleEndian(info[32..]);
                    target = UnicodeZ(info[..size], unicodeBase) + (unicodeSuffix > 0 ? UnicodeZ(info[..size], unicodeSuffix) : string.Empty);
                }
                else
                {
                    target = AnsiZ(info[..size], basePath, ansi) + AnsiZ(info[..size], suffix, ansi);
                }
            }

            position += size;
        }

        var unicode = (flags & IsUnicode) != 0;
        string? Next(uint flag)
        {
            if ((flags & flag) == 0)
            {
                return null;
            }

            var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(position));
            position += 2;
            var bytes = unicode ? count * 2 : count;
            var text = unicode ? Encoding.Unicode.GetString(data, position, bytes) : DecodeAnsi(data.AsSpan(position, bytes), ansi);
            position += bytes;
            return text;
        }

        var name = Next(HasName);
        var relative = Next(HasRelativePath);
        var workingDirectory = Next(HasWorkingDir);
        var arguments = Next(HasArguments);
        _ = Next(HasIconLocation);

        // Without LinkInfo the target is only known relative to the shortcut file (see RelativePath).
        return new ShellLink(
            string.IsNullOrEmpty(target) ? null : target,
            string.IsNullOrWhiteSpace(arguments) ? null : arguments,
            string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
            name,
            relative);
    }

    private static string UnicodeZ(ReadOnlySpan<byte> data, int offset)
    {
        var slice = data[offset..];
        var end = 0;
        while (end + 1 < slice.Length && (slice[end] != 0 || slice[end + 1] != 0))
        {
            end += 2;
        }

        return Encoding.Unicode.GetString(slice[..end]);
    }

    private static string AnsiZ(ReadOnlySpan<byte> data, int offset, Encoding? ansi)
    {
        if (offset <= 0 || offset >= data.Length)
        {
            return string.Empty;
        }

        var slice = data[offset..];
        var end = slice.IndexOf((byte)0);
        return DecodeAnsi(end < 0 ? slice : slice[..end], ansi);
    }

    private static string DecodeAnsi(ReadOnlySpan<byte> bytes, Encoding? ansi)
    {
        if (ansi is not null)
        {
            return ansi.GetString(bytes);
        }

        var candidates = FileNameEncoding.Rank([bytes.ToArray()], 1);
        return FileNameEncoding.Get(candidates[0].Score >= 0 ? candidates[0].Name : FileNameEncoding.ShiftJis).GetString(bytes);
    }
}
