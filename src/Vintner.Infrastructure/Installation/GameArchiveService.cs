using System.Text;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using Vintner.Core.Installation;

namespace Vintner.Infrastructure.Installation;

/// <summary>zip / 7z / rar via SharpCompress (docs/modules/04-installation.md §4), and discs that hold the game itself (§5).</summary>
internal sealed class GameArchiveService(IDiscImageService discs) : IGameArchiveService
{
    private static readonly string[] Extensions = [".zip", ".7z", ".rar", ".001"];

    public bool IsArchive(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Extensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
        {
            return File.Exists(path);
        }

        if (discs.IsDiscImage(path))
        {
            return true;
        }

        try
        {
            Span<byte> header = stackalloc byte[6];
            using var file = File.OpenRead(path);
            var read = file.Read(header);
            return read >= 4 && (header[..4].SequenceEqual("PK\x03\x04"u8)
                                 || (read == 6 && header.SequenceEqual(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }))
                                 || (read >= 6 && header[..6].SequenceEqual("Rar!\x1A\x07"u8)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public Task<ArchiveInspection> InspectAsync(string path, string? password = null, CancellationToken cancellationToken = default) =>
        discs.IsDiscImage(path) ? InspectDiscAsync(path, cancellationToken) : Task.Run(() => Inspect(path, password), cancellationToken);

    private async Task<ArchiveInspection> InspectDiscAsync(string path, CancellationToken cancellationToken)
    {
        var disc = await discs.InspectAsync(path, cancellationToken).ConfigureAwait(false);
        return new ArchiveInspection
        {
            Path = path,
            Encodings = [new EncodingCandidate(FileNameEncoding.Utf8, 1, disc.Files.Take(8).ToList())],
            FileCount = disc.Files.Count,
            TotalSize = disc.TotalSize,
            RootDirectory = CommonRoot(disc.Files),
        };
    }

    private static ArchiveInspection Inspect(string path, string? password)
    {
        try
        {
            // Latin-1 keeps the raw bytes of code-page names; UTF-8 flagged names stay Unicode.
            using var archive = Open(path, password, Encoding.Latin1);
            var files = archive.Entries.Where(e => !e.IsDirectory).ToList();
            var keys = files.Select(e => e.Key ?? string.Empty).ToList();
            var isZip = archive.Type == ArchiveType.Zip;
            var raw = keys.Where(k => k.All(c => c <= 0xFF)).Select(k => Encoding.Latin1.GetBytes(k)).ToList();
            var encodings = isZip
                ? FileNameEncoding.Rank(raw)
                : [new EncodingCandidate(FileNameEncoding.Utf8, 1, keys.Take(8).ToList())];

            var encrypted = files.Any(e => e.IsEncrypted);
            var needsPassword = encrypted && (password is null || !CanRead(files.First(e => e.IsEncrypted)));
            return new ArchiveInspection
            {
                Path = path,
                Encodings = encodings,
                HasCodePageNames = isZip && raw.Any(r => r.Any(b => b >= 0x80)),
                FileCount = files.Count,
                TotalSize = files.Sum(e => e.Size),
                NeedsPassword = needsPassword,
                RootDirectory = CommonRoot(keys),
            };
        }
        catch (Exception ex) when (IsPasswordError(ex))
        {
            return new ArchiveInspection { Path = path, Encodings = [], NeedsPassword = true };
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or SharpCompressException or IndexOutOfRangeException
                                       or ArgumentException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    public Task ExtractAsync(
        string path, string destination, string encoding, string? password, IProgress<double>? progress, CancellationToken cancellationToken = default) =>
        discs.IsDiscImage(path)
            ? discs.ExtractAsync(path, destination, progress, cancellationToken)
            : Task.Run(() => Extract(path, destination, encoding, password, progress, cancellationToken), cancellationToken);

    private static void Extract(string path, string destination, string encoding, string? password, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(destination);
        var rootWithSeparator = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        try
        {
            using var archive = Open(path, password, FileNameEncoding.Get(encoding));
            var total = Math.Max(1, archive.Entries.Where(e => !e.IsDirectory).Sum(e => e.Size));
            long done = 0;

            string? Target(IEntry entry)
            {
                var key = (entry.Key ?? string.Empty).Replace('\\', '/').TrimStart('/');
                if (key.Length == 0)
                {
                    return null;
                }

                var target = Path.GetFullPath(Path.Combine(root, key));
                if (!target.StartsWith(rootWithSeparator, StringComparison.Ordinal) && target != root)
                {
                    throw new InvalidDataException($"Archive entry escapes the destination: {entry.Key}");
                }

                if (entry.IsDirectory)
                {
                    Directory.CreateDirectory(target);
                    return null;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                return target;
            }

            void Finish(IEntry entry, string target)
            {
                if (entry.LastModifiedTime is { } modified)
                {
                    File.SetLastWriteTime(target, modified);
                }

                done += entry.Size;
                progress?.Report(Math.Min(1, (double)done / total));
            }

            // Solid archives (and 7z) must be read sequentially; others allow random access.
            if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
            {
                using var reader = archive.ExtractAllEntries();
                while (reader.MoveToNextEntry())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Target(reader.Entry) is { } target)
                    {
                        using (var file = File.Create(target))
                        {
                            reader.WriteEntryTo(file);
                        }

                        Finish(reader.Entry, target);
                    }
                }
            }
            else
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Target(entry) is { } target)
                    {
                        using (var input = entry.OpenEntryStream())
                        using (var file = File.Create(target))
                        {
                            input.CopyTo(file);
                        }

                        Finish(entry, target);
                    }
                }
            }
        }
        catch (Exception ex) when (IsPasswordError(ex))
        {
            throw new InvalidDataException("Wrong or missing password.", ex);
        }
        catch (Exception ex) when (ex is SharpCompressException or NotSupportedException or IndexOutOfRangeException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    private static IArchive Open(string path, string? password, Encoding names)
    {
        var options = new ReaderOptions
        {
            Password = password,
            ArchiveEncoding = new ArchiveEncoding { Default = names },
        };
        var parts = ArchiveFactory.GetFileParts(path).Select(p => new FileInfo(p)).ToList();
        return parts.Count > 1 ? ArchiveFactory.Open(parts, options) : ArchiveFactory.Open(path, options);
    }

    private static bool CanRead(IArchiveEntry entry)
    {
        try
        {
            using var stream = entry.OpenEntryStream();
            Span<byte> buffer = stackalloc byte[16];
            _ = stream.Read(buffer);
            return true;
        }
        catch (Exception ex) when (IsPasswordError(ex) || ex is InvalidDataException or SharpCompressException)
        {
            return false;
        }
    }

    private static bool IsPasswordError(Exception ex) =>
        ex is System.Security.Cryptography.CryptographicException or SharpCompress.Common.CryptographicException
        || ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
        || ex.InnerException is { } inner && IsPasswordError(inner);

    private static string? CommonRoot(IReadOnlyList<string> keys)
    {
        string? root = null;
        foreach (var key in keys)
        {
            var parts = key.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || (root is not null && root != parts[0]))
            {
                return null;
            }

            root = parts[0];
        }

        return root;
    }
}
