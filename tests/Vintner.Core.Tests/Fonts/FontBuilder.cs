using System.Buffers.Binary;
using System.Text;

namespace Vintner.Tests.Common;

/// <summary>Builds minimal TrueType files: a <c>name</c> table and a format-4 <c>cmap</c>.</summary>
internal static class FontBuilder
{
    public static byte[] Build(IReadOnlyDictionary<ushort, string> familyByLanguage, string characters)
    {
        var name = NameTable(familyByLanguage);
        var cmap = CmapTable(characters);
        var tables = new (string Tag, byte[] Data)[] { ("cmap", cmap), ("name", name) };
        var header = 12 + (tables.Length * 16);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        W32(w, 0x00010000);
        W16(w, (ushort)tables.Length);
        w.Write(new byte[6]);
        var offset = header;
        foreach (var (tag, data) in tables)
        {
            w.Write(Encoding.ASCII.GetBytes(tag));
            W32(w, 0);
            W32(w, (uint)offset);
            W32(w, (uint)data.Length);
            offset += data.Length;
        }

        foreach (var (_, data) in tables)
        {
            w.Write(data);
        }

        return ms.ToArray();
    }

    /// <summary>A TrueType collection containing the given fonts.</summary>
    public static byte[] Collection(params byte[][] fonts)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("ttcf"u8.ToArray());
        W32(w, 0x00010000);
        W32(w, (uint)fonts.Length);
        var offset = 12 + (fonts.Length * 4);
        foreach (var font in fonts)
        {
            W32(w, (uint)offset);
            offset += font.Length;
        }

        foreach (var font in fonts)
        {
            // Table offsets inside each font are relative to the file start.
            var copy = (byte[])font.Clone();
            var start = (uint)(ms.Length);
            var count = BinaryPrimitives.ReadUInt16BigEndian(copy.AsSpan(4));
            for (var i = 0; i < count; i++)
            {
                var at = 12 + (i * 16) + 8;
                BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(at), BinaryPrimitives.ReadUInt32BigEndian(copy.AsSpan(at)) + start);
            }

            w.Write(copy);
        }

        return ms.ToArray();
    }

    private static byte[] NameTable(IReadOnlyDictionary<ushort, string> names)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        var strings = names.Select(kv => (kv.Key, Bytes: Encoding.BigEndianUnicode.GetBytes(kv.Value))).ToList();
        W16(w, 0);
        W16(w, (ushort)strings.Count);
        W16(w, (ushort)(6 + (strings.Count * 12)));
        var offset = 0;
        foreach (var (language, bytes) in strings)
        {
            W16(w, 3);
            W16(w, 1);
            W16(w, language);
            W16(w, 1);
            W16(w, (ushort)bytes.Length);
            W16(w, (ushort)offset);
            offset += bytes.Length;
        }

        foreach (var (_, bytes) in strings)
        {
            w.Write(bytes);
        }

        return ms.ToArray();
    }

    private static byte[] CmapTable(string characters)
    {
        var chars = characters.Distinct().OrderBy(c => c).ToList();
        var segments = chars.Count + 1;
        using var sub = new MemoryStream();
        using (var w = new BinaryWriter(sub, Encoding.UTF8, leaveOpen: true))
        {
            W16(w, 4);
            W16(w, (ushort)(16 + (segments * 8)));
            W16(w, 0);
            W16(w, (ushort)(segments * 2));
            w.Write(new byte[6]);
            foreach (var c in chars)
            {
                W16(w, c);
            }

            W16(w, 0xFFFF);
            W16(w, 0);
            foreach (var c in chars)
            {
                W16(w, c);
            }

            W16(w, 0xFFFF);
            for (var i = 0; i < chars.Count; i++)
            {
                W16(w, (ushort)(1 + i - chars[i])); // delta maps to glyph i+1
            }

            W16(w, 1);
            for (var i = 0; i < segments; i++)
            {
                W16(w, 0);
            }
        }

        using var ms = new MemoryStream();
        using var t = new BinaryWriter(ms);
        W16(t, 0);
        W16(t, 1);
        W16(t, 3);
        W16(t, 1);
        W32(t, 12);
        t.Write(sub.ToArray());
        return ms.ToArray();
    }

    private static void W16(BinaryWriter w, ushort v)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, v);
        w.Write(b);
    }

    private static void W32(BinaryWriter w, uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        w.Write(b);
    }
}
