using System.Buffers.Binary;
using System.Text;

namespace Vintner.Core.Fonts;

/// <summary>One face of a font file (TrueType collections contain several).</summary>
/// <param name="Family">English (or first available) family name, used for Wine font replacements.</param>
/// <param name="LocalizedFamilies">Family names by language tag (<c>ja</c>, <c>zh-Hans</c>, …).</param>
public sealed record FontFace(string Family, IReadOnlyDictionary<string, string> LocalizedFamilies);

/// <summary>A font file and what it can display.</summary>
public sealed record FontFileInfo
{
    public required string Path { get; init; }

    public required IReadOnlyList<FontFace> Faces { get; init; }

    /// <summary>Contains kana and common kanji.</summary>
    public bool SupportsJapanese { get; init; }

    /// <summary>Contains common simplified Chinese characters.</summary>
    public bool SupportsChinese { get; init; }

    public long Size { get; init; }

    public string Family => Faces[0].Family;

    /// <summary>Mincho / Song / Ming / Serif style (used for "MS Mincho" replacements).</summary>
    public bool IsSerif => Faces.Any(f => LooksSerif(f.Family) || f.LocalizedFamilies.Values.Any(LooksSerif));

    public string DisplayName(string language)
    {
        var face = Faces[0];
        var prefix = language.Split('-')[0];
        return face.LocalizedFamilies.FirstOrDefault(kv => kv.Key == language).Value
               ?? face.LocalizedFamilies.FirstOrDefault(kv => kv.Key.Split('-')[0] == prefix).Value
               ?? face.Family;
    }

    private static bool LooksSerif(string name) =>
        name.Contains("Serif", StringComparison.OrdinalIgnoreCase) && !name.Contains("Sans", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Mincho", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Ming", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Song", StringComparison.OrdinalIgnoreCase)
        || name.Contains("明朝", StringComparison.Ordinal)
        || name.Contains('宋', StringComparison.Ordinal)
        || name.Contains("明體", StringComparison.Ordinal);
}

/// <summary>
/// Reads family names (<c>name</c> table) and character coverage (<c>cmap</c>) from TrueType /
/// OpenType files and collections. Only the needed tables are read, so large CJK collections
/// are cheap to inspect.
/// </summary>
public static class FontReader
{
    public static readonly string[] Extensions = [".ttf", ".ttc", ".otf", ".otc"];

    private const uint TagTtcf = 0x74746366; // 'ttcf'
    private const uint TagName = 0x6E616D65; // 'name'
    private const uint TagCmap = 0x636D6170; // 'cmap'

    private static readonly Dictionary<int, string> Languages = new()
    {
        [0x0409] = "en",
        [0x0411] = "ja",
        [0x0804] = "zh-Hans",
        [0x1004] = "zh-Hans",
        [0x0404] = "zh-Hant",
        [0x0C04] = "zh-Hant",
        [0x0412] = "ko",
    };

    public static bool IsFontFile(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads a font file, or returns null when it is not a supported font.</summary>
    public static FontFileInfo? TryRead(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Read(stream, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException
                                       or ArgumentOutOfRangeException or ArgumentException)
        {
            return null;
        }
    }

    /// <exception cref="InvalidDataException">Not a font.</exception>
    public static FontFileInfo Read(Stream stream, string path)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var offsets = new List<long>();
        var tag = ReadUInt32(stream, 0);
        if (tag == TagTtcf)
        {
            var count = ReadUInt32(stream, 8);
            if (count is 0 or > 64)
            {
                throw new InvalidDataException("Invalid font collection.");
            }

            for (var i = 0; i < count; i++)
            {
                offsets.Add(ReadUInt32(stream, 12 + (i * 4)));
            }
        }
        else if (tag is 0x00010000 or 0x4F54544F /* OTTO */ or 0x74727565 /* true */)
        {
            offsets.Add(0);
        }
        else
        {
            throw new InvalidDataException("Not a TrueType/OpenType font.");
        }

        var faces = new List<FontFace>();
        bool japanese = false, chinese = false;
        foreach (var offset in offsets)
        {
            var tables = ReadTables(stream, offset);
            if (tables.TryGetValue(TagName, out var name) && ReadNames(stream, name.Offset, name.Length) is { } face)
            {
                faces.Add(face);
            }

            if (faces.Count == 1 && tables.TryGetValue(TagCmap, out var cmap))
            {
                // The first face is representative of a collection's coverage.
                var lookup = ReadCmap(stream, cmap.Offset);
                japanese = lookup('あ') && lookup('ア') && lookup('漢');
                chinese = lookup('汉') && lookup('这') && lookup('们');
            }
        }

        if (faces.Count == 0)
        {
            throw new InvalidDataException("The font has no names.");
        }

        return new FontFileInfo
        {
            Path = path,
            Faces = faces.DistinctBy(f => f.Family).ToList(),
            SupportsJapanese = japanese,
            SupportsChinese = chinese,
            Size = stream.Length,
        };
    }

    private static Dictionary<uint, (long Offset, long Length)> ReadTables(Stream stream, long offset)
    {
        var count = ReadUInt16(stream, offset + 4);
        var bytes = ReadBytes(stream, offset + 12, count * 16);
        var tables = new Dictionary<uint, (long, long)>();
        for (var i = 0; i < count; i++)
        {
            var record = bytes.AsSpan(i * 16, 16);
            tables[BinaryPrimitives.ReadUInt32BigEndian(record)] =
                (BinaryPrimitives.ReadUInt32BigEndian(record[8..]), BinaryPrimitives.ReadUInt32BigEndian(record[12..]));
        }

        return tables;
    }

    private static FontFace? ReadNames(Stream stream, long offset, long length)
    {
        var table = ReadBytes(stream, offset, (int)Math.Min(length, 1 << 20));
        var span = table.AsSpan();
        var count = BinaryPrimitives.ReadUInt16BigEndian(span[2..]);
        var storage = BinaryPrimitives.ReadUInt16BigEndian(span[4..]);
        string? english = null, first = null;
        var localized = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var record = span.Slice(6 + (i * 12), 12);
            var platform = BinaryPrimitives.ReadUInt16BigEndian(record);
            var language = BinaryPrimitives.ReadUInt16BigEndian(record[4..]);
            var nameId = BinaryPrimitives.ReadUInt16BigEndian(record[6..]);
            var size = BinaryPrimitives.ReadUInt16BigEndian(record[8..]);
            var start = storage + BinaryPrimitives.ReadUInt16BigEndian(record[10..]);

            // Typographic family (16) is preferred; family (1) is what Windows apps usually see.
            if (platform != 3 || nameId is not (1 or 16) || start + size > table.Length)
            {
                continue;
            }

            var value = Encoding.BigEndianUnicode.GetString(table, start, size).Trim('\0', ' ');
            if (value.Length == 0)
            {
                continue;
            }

            if (nameId == 1 || !localized.ContainsKey(Languages.GetValueOrDefault(language, "?")))
            {
                if (language == 0x0409 && (english is null || nameId == 1))
                {
                    english = value;
                }

                if (Languages.TryGetValue(language, out var tag) && tag != "en" && (nameId == 1 || !localized.ContainsKey(tag)))
                {
                    localized[tag] = value;
                }

                first ??= value;
            }
        }

        var family = english ?? first;
        return family is null ? null : new FontFace(family, localized);
    }

    /// <summary>Returns a predicate telling whether a BMP character has a glyph.</summary>
    private static Func<char, bool> ReadCmap(Stream stream, long offset)
    {
        var count = ReadUInt16(stream, offset + 2);
        var records = ReadBytes(stream, offset + 4, count * 8);
        long? format4 = null, format12 = null;
        for (var i = 0; i < count; i++)
        {
            var record = records.AsSpan(i * 8, 8);
            var platform = BinaryPrimitives.ReadUInt16BigEndian(record);
            var encoding = BinaryPrimitives.ReadUInt16BigEndian(record[2..]);
            var subtable = offset + BinaryPrimitives.ReadUInt32BigEndian(record[4..]);
            var format = ReadUInt16(stream, subtable);
            if (platform is 3 or 0 && format == 12 && encoding is 10 or 4 or 6)
            {
                format12 = subtable;
            }
            else if (platform is 3 or 0 && format == 4 && encoding is 1 or 3)
            {
                format4 ??= subtable;
            }
        }

        if (format12 is { } f12)
        {
            var groups = ReadUInt32(stream, f12 + 12);
            var data = ReadBytes(stream, f12 + 16, (int)Math.Min(groups, 1 << 16) * 12);
            return c =>
            {
                for (var g = 0; g < data.Length / 12; g++)
                {
                    var group = data.AsSpan(g * 12, 12);
                    if (c >= BinaryPrimitives.ReadUInt32BigEndian(group) && c <= BinaryPrimitives.ReadUInt32BigEndian(group[4..]))
                    {
                        return true;
                    }
                }

                return false;
            };
        }

        if (format4 is { } f4)
        {
            var length = ReadUInt16(stream, f4 + 2);
            var data = ReadBytes(stream, f4, length);
            return c => Format4HasGlyph(data, c);
        }

        return _ => false;
    }

    private static bool Format4HasGlyph(byte[] data, char c)
    {
        var span = data.AsSpan();
        var segments = BinaryPrimitives.ReadUInt16BigEndian(span[6..]) / 2;
        var ends = 14;
        var starts = ends + (segments * 2) + 2;
        var deltas = starts + (segments * 2);
        var ranges = deltas + (segments * 2);
        for (var i = 0; i < segments; i++)
        {
            var end = BinaryPrimitives.ReadUInt16BigEndian(span[(ends + (i * 2))..]);
            if (c > end)
            {
                continue;
            }

            var start = BinaryPrimitives.ReadUInt16BigEndian(span[(starts + (i * 2))..]);
            if (c < start)
            {
                return false;
            }

            var delta = BinaryPrimitives.ReadInt16BigEndian(span[(deltas + (i * 2))..]);
            var rangePosition = ranges + (i * 2);
            var range = BinaryPrimitives.ReadUInt16BigEndian(span[rangePosition..]);
            if (range == 0)
            {
                return (ushort)(c + delta) != 0;
            }

            var glyphPosition = rangePosition + range + ((c - start) * 2);
            return glyphPosition + 2 <= data.Length && BinaryPrimitives.ReadUInt16BigEndian(span[glyphPosition..]) != 0;
        }

        return false;
    }

    private static byte[] ReadBytes(Stream stream, long offset, int count)
    {
        if (offset < 0 || offset + count > stream.Length)
        {
            throw new InvalidDataException("Font table out of range.");
        }

        var buffer = new byte[count];
        stream.Position = offset;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static ushort ReadUInt16(Stream stream, long offset) => BinaryPrimitives.ReadUInt16BigEndian(ReadBytes(stream, offset, 2));

    private static uint ReadUInt32(Stream stream, long offset) => BinaryPrimitives.ReadUInt32BigEndian(ReadBytes(stream, offset, 4));
}
