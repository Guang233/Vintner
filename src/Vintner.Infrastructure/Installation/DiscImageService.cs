using System.Text;
using DiscUtils;
using DiscUtils.Iso9660;
using DiscUtils.Udf;
using Vintner.Core.Installation;

namespace Vintner.Infrastructure.Installation;

/// <summary>ISO 9660 (with Joliet) and UDF via DiscUtils (docs/modules/04-installation.md §5).</summary>
internal sealed class DiscImageService : IDiscImageService
{
    private const int MaxDepth = 32;

    private static readonly string[] Extensions = [".iso", ".mdf", ".img", ".bin"];

    public bool IsDiscImage(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var image = Image(path);
        if (!File.Exists(image) || !Extensions.Contains(Path.GetExtension(image), StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            using var file = File.OpenRead(image);
            return DiscSectorStream.Detect(file) is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public Task<DiscInspection> InspectAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => Read(path, disc =>
        {
            var files = Files(disc, string.Empty, 0).ToList();
            var autorun = files.FirstOrDefault(f => f.Name.Equals("autorun.inf", StringComparison.OrdinalIgnoreCase));
            string? commands = null;
            if (autorun.Source is not null)
            {
                using var reader = new StreamReader(disc.OpenFile(autorun.Source, FileMode.Open, FileAccess.Read), Encoding.Latin1);
                commands = reader.ReadToEnd();
            }

            var names = files.Select(f => f.Name).ToList();
            return new DiscInspection
            {
                // Without the padding, as installers compare labels: NULs, spaces, or space bytes read as UTF-16 (U+2020).
                Label = (disc.VolumeLabel ?? string.Empty).Split('\0')[0].TrimEnd('\u2020').Trim(),
                Files = names,
                TotalSize = files.Sum(f => f.Size),
                Installers = DiscInstallers.Find(names, commands),
            };
        }), cancellationToken);

    public Task ExtractAsync(string path, string destination, IProgress<double>? progress, CancellationToken cancellationToken = default) =>
        Task.Run(() => Read(path, disc =>
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
            Directory.CreateDirectory(root);
            var files = Files(disc, string.Empty, 0).ToList();
            var total = Math.Max(1, files.Sum(f => f.Size));
            long done = 0;
            var buffer = new byte[1 << 20];
            foreach (var file in files)
            {
                var target = Path.GetFullPath(Path.Combine(root, file.Name));
                if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"File name escapes the destination: {file.Name}");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using (var input = disc.OpenFile(file.Source, FileMode.Open, FileAccess.Read))
                using (var output = File.Create(target))
                {
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, read);
                        done += read;
                        progress?.Report(Math.Min(1, (double)done / total));
                    }

                    if (output.Length != file.Size)
                    {
                        throw new InvalidDataException($"The image is incomplete: {file.Name}");
                    }
                }

                var modified = disc.GetLastWriteTimeUtc(file.Source);
                if (modified.Year >= 1980)
                {
                    File.SetLastWriteTimeUtc(target, modified);
                }
            }

            return true;
        }), cancellationToken);

    /// <summary>The image itself when its description (<c>.cue</c>, <c>.mds</c>) was picked.</summary>
    private static string Image(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".mds" => Sibling(path, ".mdf"),
            ".cue" => Sibling(path, ".bin", ".img"),
            _ => path,
        };

    private static string Sibling(string path, params string[] extensions)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        return Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(path))!)
                   .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == stem && extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
               ?? path;
    }

    private static T Read<T>(string path, Func<DiscFileSystem, T> read)
    {
        try
        {
            using var file = File.OpenRead(Image(path));
            using var sectors = DiscSectorStream.Detect(file) ?? throw new InvalidDataException("No data disc was found in the file.");
            using var disc = Open(sectors);
            return read(disc);
        }
        catch (Exception ex) when (ex is InvalidFileSystemException or NotSupportedException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    private static DiscFileSystem Open(Stream sectors)
    {
        // DVDs often have both: UDF has the full names and files over 4 GB.
        if (UdfReader.Detect(sectors))
        {
            return new UdfReader(sectors);
        }

        sectors.Position = 0;
        return new CDReader(sectors, joliet: true, hideVersions: true);
    }

    private static IEnumerable<(string Source, string Name, long Size)> Files(DiscFileSystem disc, string directory, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException("The folders of the image are nested too deeply.");
        }

        foreach (var file in disc.GetFiles(directory))
        {
            // ISO 9660 writes "README." for a name without extension.
            yield return (file, file.Replace('\\', '/').Trim('/').TrimEnd('.'), disc.GetFileLength(file));
        }

        foreach (var child in disc.GetDirectories(directory))
        {
            foreach (var file in Files(disc, child, depth + 1))
            {
                yield return file;
            }
        }
    }
}
