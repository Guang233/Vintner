using System.IO.Compression;
using System.Text;
using Vintner.Core.Platform;

namespace Vintner.Core.Diagnostics;

/// <summary>
/// A zip for bug reports: system information, settings and recent logs, with credentials
/// masked. Stored secrets never leave the keyring; they are not part of the bundle.
/// </summary>
public static class DiagnosticsBundle
{
    /// <summary>Application logs of this many days are included.</summary>
    public const int Days = 7;

    /// <summary>Launch logs of this many games (most recent first) are included.</summary>
    public const int Games = 10;

    public static async Task CreateAsync(IAppPaths paths, string destination, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(destination);
        var temp = destination + ".tmp";
        await using (var stream = File.Create(temp))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            await AddTextAsync(zip, "system.txt", SystemInfo.Format(paths), cancellationToken).ConfigureAwait(false);
            if (File.Exists(paths.SettingsPath))
            {
                await AddFileAsync(zip, "settings.json", paths.SettingsPath, cancellationToken).ConfigureAwait(false);
            }

            if (Directory.Exists(paths.LogsDirectory))
            {
                foreach (var log in new DirectoryInfo(paths.LogsDirectory).EnumerateFiles("vintner-*.log")
                             .Where(f => f.LastWriteTimeUtc >= now.UtcDateTime.AddDays(-Days)))
                {
                    await AddFileAsync(zip, "logs/" + log.Name, log.FullName, cancellationToken).ConfigureAwait(false);
                }

                var crashes = Path.Combine(paths.LogsDirectory, "crashes");
                if (Directory.Exists(crashes))
                {
                    foreach (var report in new DirectoryInfo(crashes).EnumerateFiles("crash-*.txt")
                                 .Where(f => f.LastWriteTimeUtc >= now.UtcDateTime.AddDays(-Days)))
                    {
                        await AddFileAsync(zip, "logs/crashes/" + report.Name, report.FullName, cancellationToken).ConfigureAwait(false);
                    }
                }

                var games = Path.Combine(paths.LogsDirectory, "games");
                if (Directory.Exists(games))
                {
                    var recent = new DirectoryInfo(games).EnumerateDirectories()
                        .Select(d => (Directory: d, Latest: d.EnumerateFiles("*.log").MaxBy(f => f.LastWriteTimeUtc)))
                        .Where(x => x.Latest is not null)
                        .OrderByDescending(x => x.Latest!.LastWriteTimeUtc)
                        .Take(Games);
                    foreach (var (directory, latest) in recent)
                    {
                        await AddFileAsync(zip, $"logs/games/{directory.Name}/{latest!.Name}", latest.FullName, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        File.Move(temp, destination, overwrite: true);
    }

    private static async Task AddFileAsync(ZipArchive zip, string name, string path, CancellationToken cancellationToken)
    {
        string text;
        try
        {
            // The current log is still open for writing.
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            text = $"(could not read {path}: {ex.Message})";
        }

        await AddTextAsync(zip, name, text, cancellationToken).ConfigureAwait(false);
    }

    private static async Task AddTextAsync(ZipArchive zip, string name, string text, CancellationToken cancellationToken)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var writer = new StreamWriter(await entry.OpenAsync(cancellationToken).ConfigureAwait(false), new UTF8Encoding(false));
        await writer.WriteAsync(SecretRedactor.Redact(text).AsMemory(), cancellationToken).ConfigureAwait(false);
    }
}
