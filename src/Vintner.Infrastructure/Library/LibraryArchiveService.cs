using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Vintner.Core.Diagnostics;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Infrastructure.Persistence;
using Vintner.Infrastructure.Settings;

namespace Vintner.Infrastructure.Library;

/// <summary>
/// <c>vintner-export.zip</c> (docs/03-data-model.md §6): JSON of every entity plus media files;
/// prefixes and runners are not included. Import resolves id conflicts, remaps paths and
/// relocates media into this machine's data directory.
/// </summary>
internal sealed partial class LibraryArchiveService(
    IDbContextFactory<VintnerDbContext> contextFactory,
    IAppPaths paths,
    ISettingsService settings,
    TimeProvider time,
    ILogger<LibraryArchiveService> logger) : ILibraryArchive
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        IgnoreReadOnlyProperties = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private string MediaRoot => Path.Combine(paths.DataDirectory, "media");

    public async Task<ArchiveManifest> ExportAsync(string destination, bool includeMedia, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var games = await db.Games.AsNoTracking().Include(g => g.LaunchProfiles).ToListAsync(cancellationToken).ConfigureAwait(false);
        var sessions = await db.PlaySessions.AsNoTracking().Where(s => s.State != SessionState.Running).ToListAsync(cancellationToken).ConfigureAwait(false);
        var collections = await db.Collections.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var links = await db.MetadataLinks.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var snapshots = await db.SteamPlaytimeSnapshots.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var media = includeMedia ? MediaFiles(games).ToList() : [];

        var manifest = new ArchiveManifest
        {
            AppVersion = SystemInfo.Version,
            ExportedAt = time.GetUtcNow(),
            SourceDataDirectory = paths.DataDirectory,
            Platform = OperatingSystem.IsWindows() ? "windows" : "linux",
            Games = games.Count,
            Sessions = sessions.Count,
            Collections = collections.Count,
            HasMedia = media.Count > 0,
            HasSettings = true,
        };

        var temp = destination + ".tmp";
        await using (var stream = File.Create(temp))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            await WriteAsync(zip, "manifest.json", manifest, cancellationToken).ConfigureAwait(false);
            await WriteAsync(zip, "games.json", games, cancellationToken).ConfigureAwait(false);
            await WriteAsync(zip, "sessions.json", sessions, cancellationToken).ConfigureAwait(false);
            await WriteAsync(zip, "collections.json", collections, cancellationToken).ConfigureAwait(false);
            await WriteAsync(zip, "metadata-links.json", links, cancellationToken).ConfigureAwait(false);
            await WriteAsync(zip, "steam-snapshots.json", snapshots, cancellationToken).ConfigureAwait(false);
            var entry = zip.CreateEntry("settings.json");
            await using (var output = await entry.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(output, settings.Current, JsonSettingsService.SerializerOptions, cancellationToken).ConfigureAwait(false);
            }

            foreach (var file in media)
            {
                // Images are already compressed.
                await zip.CreateEntryFromFileAsync(file, "media/" + Path.GetRelativePath(MediaRoot, file).Replace('\\', '/'), CompressionLevel.NoCompression, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        File.Move(temp, destination, overwrite: true);
        LogExported(destination, games.Count, sessions.Count, media.Count);
        return manifest;
    }

    public async Task<ImportPreview> PreviewAsync(string archive, CancellationToken cancellationToken = default)
    {
        using var zip = await OpenAsync(archive, cancellationToken).ConfigureAwait(false);
        var manifest = await ReadManifestAsync(zip, cancellationToken).ConfigureAwait(false);
        var games = await ReadAsync<List<Game>>(zip, "games.json", cancellationToken).ConfigureAwait(false) ?? [];
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var existing = (await db.Games.Select(g => g.Id).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        var missing = games.Where(g => g.Kind != GameKind.Steam && g.InstallDirectory.Length > 0 && !Directory.Exists(g.InstallDirectory))
            .Select(g => g.InstallDirectory)
            .ToList();
        return new ImportPreview(
            manifest,
            games.Count(g => !existing.Contains(g.Id)),
            games.Count(g => existing.Contains(g.Id)),
            missing.Count,
            PathRemap.Suggest(missing));
    }

    public async Task<ImportResult> ImportAsync(string archive, ImportOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        using var zip = await OpenAsync(archive, cancellationToken).ConfigureAwait(false);
        var manifest = await ReadManifestAsync(zip, cancellationToken).ConfigureAwait(false);
        var games = await ReadAsync<List<Game>>(zip, "games.json", cancellationToken).ConfigureAwait(false) ?? [];
        var sessions = await ReadAsync<List<PlaySession>>(zip, "sessions.json", cancellationToken).ConfigureAwait(false) ?? [];
        var collections = await ReadAsync<List<GameCollection>>(zip, "collections.json", cancellationToken).ConfigureAwait(false) ?? [];
        var links = await ReadAsync<List<MetadataLink>>(zip, "metadata-links.json", cancellationToken).ConfigureAwait(false) ?? [];
        var snapshots = await ReadAsync<List<SteamPlaytimeSnapshot>>(zip, "steam-snapshots.json", cancellationToken).ConfigureAwait(false) ?? [];

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var existingGames = (await db.Games.Select(g => g.Id).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        var prefixes = (await db.Prefixes.Select(p => p.Id).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();

        // Old game id → id in this library (null: not imported).
        var ids = new Dictionary<Guid, Guid>();
        var imported = new List<Game>();
        int added = 0, replaced = 0, skipped = 0;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var game in games)
        {
            var oldId = game.Id;
            if (existingGames.Contains(oldId))
            {
                switch (options.Conflict)
                {
                    case ImportConflict.Skip:
                        ids[oldId] = oldId;
                        skipped++;
                        continue;
                    case ImportConflict.Overwrite:
                        await db.Games.Where(g => g.Id == oldId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                        replaced++;
                        break;
                    default:
                        game.Id = Guid.NewGuid();
                        added++;
                        break;
                }
            }
            else
            {
                added++;
            }

            ids[oldId] = game.Id;
            Prepare(game, oldId, options.Mappings, manifest, prefixes);
            imported.Add(game);
            db.Games.Add(game);
        }

        var importedIds = imported.Select(g => g.Id).ToHashSet();
        var sessionCount = 0;
        foreach (var session in sessions)
        {
            if (ids.TryGetValue(session.GameId, out var gameId) && importedIds.Contains(gameId))
            {
                session.Id = Guid.NewGuid();
                session.GameId = gameId;
                db.PlaySessions.Add(session);
                sessionCount++;
            }
        }

        foreach (var link in links)
        {
            if (ids.TryGetValue(link.GameId, out var gameId) && importedIds.Contains(gameId))
            {
                link.Id = Guid.NewGuid();
                link.GameId = gameId;
                db.MetadataLinks.Add(link);
            }
        }

        var existingSnapshots = (await db.SteamPlaytimeSnapshots.Select(s => s.Id).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        db.SteamPlaytimeSnapshots.AddRange(snapshots.Where(s => !existingSnapshots.Contains(s.Id)));

        var collectionCount = await ImportCollectionsAsync(db, collections, ids, options.Conflict, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        await ExtractMediaAsync(zip, ids, importedIds, cancellationToken).ConfigureAwait(false);
        if (options.ImportSettings && zip.GetEntry("settings.json") is { } entry)
        {
            await ImportSettingsAsync(entry, options.Mappings, cancellationToken).ConfigureAwait(false);
        }

        LogImported(archive, added, replaced, skipped, sessionCount);
        return new ImportResult(added, replaced, skipped, sessionCount, collectionCount);
    }

    /// <summary>New profile ids, remapped paths, relocated media, and no dangling prefix.</summary>
    private void Prepare(Game game, Guid oldId, IReadOnlyList<PathMapping> mappings, ArchiveManifest manifest, HashSet<Guid> prefixes)
    {
        game.InstallDirectory = PathRemap.Apply(game.InstallDirectory, mappings);
        game.Settings = Remap(game.Settings, mappings);
        foreach (var profile in game.LaunchProfiles)
        {
            profile.Id = Guid.NewGuid();
            profile.GameId = game.Id;
            if (IsRooted(profile.Executable))
            {
                profile.Executable = PathRemap.Apply(profile.Executable, mappings);
            }

            profile.Settings = Remap(profile.Settings, mappings);
        }

        if (game.PrefixId is { } prefix && !prefixes.Contains(prefix))
        {
            game.PrefixId = null;
        }

        string sourceMedia = Path.Combine(manifest.SourceDataDirectory, "media");
        MediaRef? Relocate(MediaRef? media)
        {
            if (media?.LocalPath is not { } local)
            {
                return media;
            }

            var normalized = local.Replace('\\', '/');
            var root = sourceMedia.Replace('\\', '/').TrimEnd('/') + "/";
            if (!normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return media;
            }

            var relative = normalized[root.Length..];
            var oldFolder = oldId.ToString("N");
            if (relative.StartsWith(oldFolder + "/", StringComparison.OrdinalIgnoreCase))
            {
                relative = game.Id.ToString("N") + relative[oldFolder.Length..];
            }

            return media with { LocalPath = Path.Combine(MediaRoot, relative.Replace('/', Path.DirectorySeparatorChar)) };
        }

        game.Cover = Relocate(game.Cover);
        game.Hero = Relocate(game.Hero);
        game.Logo = Relocate(game.Logo);
        game.Screenshots = [.. game.Screenshots.Select(s => Relocate(s)!)];
    }

    private static Core.Launching.LaunchSettings Remap(Core.Launching.LaunchSettings launch, IReadOnlyList<PathMapping> mappings) =>
        launch.WorkingDirectory is { } directory ? launch with { WorkingDirectory = PathRemap.Apply(directory, mappings) } : launch;

    private static bool IsRooted(string path) =>
        Path.IsPathRooted(path) || (path.Length >= 2 && path[1] == ':') || path.StartsWith('/');

    private static async Task<int> ImportCollectionsAsync(
        VintnerDbContext db, List<GameCollection> collections, Dictionary<Guid, Guid> ids, ImportConflict conflict, CancellationToken cancellationToken)
    {
        var existing = await db.Collections.ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        var order = existing.Count == 0 ? 0 : existing.Values.Max(c => c.Order) + 1;
        var count = 0;
        foreach (var collection in collections)
        {
            collection.GameIds = [.. collection.GameIds.Where(ids.ContainsKey).Select(id => ids[id]).Distinct()];
            if (existing.TryGetValue(collection.Id, out var current))
            {
                if (conflict == ImportConflict.Skip)
                {
                    // Same collection: keep it, but add the imported members.
                    current.GameIds = [.. current.GameIds.Union(collection.GameIds)];
                    continue;
                }

                if (conflict == ImportConflict.Overwrite)
                {
                    current.Name = collection.Name;
                    current.Rule = collection.Rule;
                    current.GameIds = collection.GameIds;
                    count++;
                    continue;
                }

                collection.Id = Guid.NewGuid();
            }

            collection.Order = order++;
            db.Collections.Add(collection);
            count++;
        }

        return count;
    }

    private async Task ExtractMediaAsync(ZipArchive zip, Dictionary<Guid, Guid> ids, HashSet<Guid> imported, CancellationToken cancellationToken)
    {
        var folders = ids.Where(kv => imported.Contains(kv.Value)).ToDictionary(kv => kv.Key.ToString("N"), kv => kv.Value.ToString("N"), StringComparer.OrdinalIgnoreCase);
        var root = Path.GetFullPath(MediaRoot) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("media/", StringComparison.Ordinal) && e.Name.Length > 0))
        {
            var relative = entry.FullName["media/".Length..];
            var slash = relative.IndexOf('/', StringComparison.Ordinal);
            if (slash <= 0 || !folders.TryGetValue(relative[..slash], out var folder))
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(MediaRoot, folder, relative[(slash + 1)..].Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.Ordinal))
            {
                continue; // Path traversal.
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await entry.ExtractToFileAsync(target, overwrite: true, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ImportSettingsAsync(ZipArchiveEntry entry, IReadOnlyList<PathMapping> mappings, CancellationToken cancellationToken)
    {
        await using var stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        var imported = await JsonSerializer.DeserializeAsync<AppSettings>(stream, JsonSettingsService.SerializerOptions, cancellationToken).ConfigureAwait(false);
        if (imported is null)
        {
            return;
        }

        string? Map(string? path) => path is null ? null : PathRemap.Apply(path, mappings);
        Core.Fonts.FontChoice? MapFont(Core.Fonts.FontChoice? font) => font is null ? null : font with { Path = Map(font.Path)! };
        await settings.UpdateAsync(current => imported with
        {
            // Where this computer keeps prefixes and runners is its own matter.
            Prefixes = current.Prefixes,
            Runners = imported.Runners with { Directory = current.Runners.Directory, PastDirectories = current.Runners.PastDirectories },
            OnboardingCompleted = true,
            Install = imported.Install with { GamesDirectory = Map(imported.Install.GamesDirectory) },
            LocaleEmulator = imported.LocaleEmulator with { Path = Map(imported.LocaleEmulator.Path) },
            Fonts = imported.Fonts with
            {
                JapaneseSans = MapFont(imported.Fonts.JapaneseSans),
                JapaneseSerif = MapFont(imported.Fonts.JapaneseSerif),
                Chinese = MapFont(imported.Fonts.Chinese),
            },
        }, cancellationToken).ConfigureAwait(false);
    }

    private IEnumerable<string> MediaFiles(IEnumerable<Game> games)
    {
        var root = Path.GetFullPath(MediaRoot) + Path.DirectorySeparatorChar;
        return games
            .SelectMany(g => new[] { g.Cover, g.Hero, g.Logo }.Concat(g.Screenshots))
            .Select(m => m?.LocalPath)
            .OfType<string>()
            .Select(Path.GetFullPath)
            .Where(p => p.StartsWith(root, StringComparison.Ordinal) && File.Exists(p))
            .Distinct(StringComparer.Ordinal);
    }

    private static async Task<ZipArchive> OpenAsync(string archive, CancellationToken cancellationToken)
    {
        try
        {
            return await ZipFile.OpenReadAsync(archive, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException("Not a Vintner export.", ex);
        }
    }

    private static async Task<ArchiveManifest> ReadManifestAsync(ZipArchive zip, CancellationToken cancellationToken)
    {
        var manifest = await ReadAsync<ArchiveManifest>(zip, "manifest.json", cancellationToken).ConfigureAwait(false);
        if (manifest is null || manifest.Format != ArchiveManifest.FormatName)
        {
            throw new InvalidDataException("Not a Vintner export.");
        }

        if (manifest.Version > ArchiveManifest.CurrentVersion)
        {
            throw new InvalidDataException($"The export was made by a newer Vintner ({manifest.AppVersion}).");
        }

        return manifest;
    }

    private static async Task WriteAsync<T>(ZipArchive zip, string name, T value, CancellationToken cancellationToken)
    {
        var entry = zip.CreateEntry(name);
        await using var stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await JsonSerializer.SerializeAsync(stream, value, Json, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T?> ReadAsync<T>(ZipArchive zip, string name, CancellationToken cancellationToken)
    {
        if (zip.GetEntry(name) is not { } entry)
        {
            return default;
        }

        await using var stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(stream, Json, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{name} is damaged.", ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Exported the library to {Path}: {Games} games, {Sessions} sessions, {Media} media files")]
    private partial void LogExported(string path, int games, int sessions, int media);

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported {Path}: {Added} added, {Replaced} replaced, {Skipped} skipped, {Sessions} sessions")]
    private partial void LogImported(string path, int added, int replaced, int skipped, int sessions);
}
