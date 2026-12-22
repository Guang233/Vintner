namespace Vintner.Infrastructure.Installation;

/// <summary>
/// The 2048 data bytes of every sector of an image. An iso stores only those; mdf, img and bin
/// images of CDs keep the raw sectors (2352 bytes, 2448 with subchannels) with headers around them.
/// </summary>
internal sealed class DiscSectorStream : Stream
{
    private const int DataSize = 2048;
    private const int DescriptorSector = 16;

    private static readonly (int Sector, int Header)[] Layouts = [(2048, 0), (2352, 16), (2352, 24), (2448, 16), (2448, 24)];

    private readonly Stream _image;
    private readonly int _sector;
    private readonly int _header;
    private long _position;

    private DiscSectorStream(Stream image, int sector, int header)
    {
        _image = image;
        _sector = sector;
        _header = header;
        Length = image.Length / sector * DataSize;
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set => _position = value;
    }

    /// <summary>Finds the layout by the volume descriptor in sector 16; null when there is none.</summary>
    public static DiscSectorStream? Detect(Stream image)
    {
        Span<byte> id = stackalloc byte[5];
        foreach (var (sector, header) in Layouts)
        {
            image.Position = ((long)DescriptorSector * sector) + header + 1;
            if (image.ReadAtLeast(id, id.Length, throwOnEndOfStream: false) == id.Length && (id.SequenceEqual("CD001"u8) || id.SequenceEqual("BEA01"u8)))
            {
                return new DiscSectorStream(image, sector, header);
            }
        }

        return null;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var total = 0;
        while (buffer.Length > 0 && _position < Length)
        {
            var (index, inside) = Math.DivRem(_position, DataSize);
            _image.Position = (index * _sector) + _header + inside;

            // Plain images are read in one go, raw ones sector by sector.
            var available = _sector == DataSize ? Length - _position : DataSize - inside;
            var read = _image.Read(buffer[..(int)Math.Min(buffer.Length, available)]);
            if (read == 0)
            {
                break;
            }

            _position += read;
            total += read;
            buffer = buffer[read..];
        }

        return total;
    }

    public override long Seek(long offset, SeekOrigin origin) => _position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _position + offset,
        _ => Length + offset,
    };

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
