using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using Vintner.Core.Net;

namespace Vintner.Infrastructure.Net;

/// <summary>
/// Extracts runner archives (docs/modules/02-runners.md §4). <c>.tar</c> and <c>.tar.gz</c> are
/// handled in-process (symbolic links and permissions kept, path traversal rejected); xz and
/// zstd fall back to the system <c>tar</c>.
/// </summary>
internal sealed class ArchiveExtractor : IArchiveExtractor
{
    public async Task ExtractAsync(string archive, string destination, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destination);
        var name = Path.GetFileName(archive);
        if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            await using var file = File.OpenRead(archive);
            await using var gzip = new GZipStream(file, CompressionMode.Decompress);
            await ExtractTarAsync(gzip, destination, cancellationToken).ConfigureAwait(false);
        }
        else if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
        {
            await using var file = File.OpenRead(archive);
            await ExtractTarAsync(file, destination, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SystemTarAsync(archive, destination, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static async Task ExtractTarAsync(Stream stream, string destination, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(destination);
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var links = new List<(string Path, string Target)>();
        await using var reader = new TarReader(stream);
        while (await reader.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } entry)
        {
            var path = Path.GetFullPath(Path.Combine(root, entry.Name));
            if (!path.StartsWith(rootWithSeparator, StringComparison.Ordinal) && path != root)
            {
                throw new InvalidDataException($"Archive entry escapes the destination: {entry.Name}");
            }

            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(path);
                    SetMode(path, entry.Mode);
                    break;
                case TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile:
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    await entry.ExtractToFileAsync(path, overwrite: true, cancellationToken).ConfigureAwait(false);
                    break;
                case TarEntryType.SymbolicLink:
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    links.Add((path, entry.LinkName));
                    break;
                case TarEntryType.HardLink:
                    var source = Path.GetFullPath(Path.Combine(root, entry.LinkName));
                    if (!source.StartsWith(rootWithSeparator, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException($"Hard link escapes the destination: {entry.Name}");
                    }

                    links.Add((path, "\0" + source));
                    break;
                default:
                    // Device files, FIFOs, global headers: not needed for runners.
                    break;
            }
        }

        // Links last, so their targets exist (hard links are copied; symbolic links are kept as-is,
        // relative targets stay inside the tree by construction of the runner archives).
        foreach (var (path, target) in links)
        {
            if (File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
            {
                File.Delete(path);
            }

            if (target.StartsWith('\0'))
            {
                File.Copy(target[1..], path);
            }
            else
            {
                File.CreateSymbolicLink(path, target);
            }
        }
    }

    private static void SetMode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode | UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static async Task SystemTarAsync(string archive, string destination, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("tar")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "-xf", archive, "-C", destination, "--no-same-owner" })
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start tar.");
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = process.StandardOutput.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidDataException($"tar failed ({process.ExitCode}): {(await stderr.ConfigureAwait(false)).Trim()}");
        }
    }
}
