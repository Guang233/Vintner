using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Settings;
using Vintner.Core.Tracking;

namespace Vintner.Core.Saves;

/// <summary>A game about whose saves there is something to tell.</summary>
public sealed record SaveNotice(Guid GameId, string Title, Exception? Error = null);

/// <summary>
/// Finds, backs up and restores save data (docs/modules/10-saves.md). Everything is in
/// <c>&lt;data&gt;/saves/&lt;game id&gt;</c>: <c>saves.json</c> with the confirmed locations, and one
/// archive per backup that also works without Vintner. Events are raised on background threads.
/// </summary>
public sealed partial class SaveBackupService : IDisposable
{
    private const string StateFile = "saves.json";
    private const string InfoEntry = "backup.json";
    private const string RegistryEntry = "registry.reg";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _root;
    private readonly LibraryService _library;
    private readonly IPrefixRepository _prefixes;
    private readonly IPlaySessionRepository _playSessions;
    private readonly GameSessionService _sessions;
    private readonly ISettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<SaveBackupService> _logger;
    private readonly IPrefixRegistry? _registry;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public SaveBackupService(
        IAppPaths paths,
        LibraryService library,
        IPrefixRepository prefixes,
        IPlaySessionRepository playSessions,
        GameSessionService sessions,
        ISettingsService settings,
        TimeProvider time,
        ILogger<SaveBackupService> logger,
        IPrefixRegistry? registry = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _root = Path.Combine(paths.DataDirectory, "saves");
        _library = library;
        _prefixes = prefixes;
        _playSessions = playSessions;
        _sessions = sessions;
        _settings = settings;
        _time = time;
        _logger = logger;
        _registry = registry;
    }

    /// <summary>A game's locations or backups changed.</summary>
    public event EventHandler<Guid>? Changed;

    /// <summary>Possible saves were found for a game that has no confirmed location; raised once per game.</summary>
    public event EventHandler<SaveNotice>? Found;

    /// <summary>An automatic backup failed.</summary>
    public event EventHandler<SaveNotice>? Failed;

    public void Attach() => _sessions.SessionEnded += OnSessionEnded;

    public void Dispose()
    {
        _sessions.SessionEnded -= OnSessionEnded;
        _lock.Dispose();
    }

    public string DirectoryOf(Guid gameId) => Path.Combine(_root, gameId.ToString("D"));

    public bool HasBackups(Guid gameId) => BackupFiles(gameId).Any();

    public Task<SaveState> GetAsync(Guid gameId, CancellationToken cancellationToken = default) =>
        LockedAsync(gameId, (_, roots, stored) =>
        {
            SaveLocationState State(SaveLocation location, bool recommended)
            {
                if (location.Root == SaveRoot.Registry)
                {
                    return new SaveLocationState(location, null, roots.RegistryFile is { } file ? SaveRegistry.Count(file, location.Path) : 0, 0, recommended);
                }

                var files = roots.Files(location);
                return new SaveLocationState(location, roots.Resolve(location), files.Count, files.Sum(f => new FileInfo(f.HostPath).Length), recommended);
            }

            return new SaveState(
                [.. stored.Locations.Select(l => State(l, true))],
                [.. stored.Candidates.Select(c => State(c.Location, c.Recommended))],
                Backups(gameId));
        }, cancellationToken);

    /// <summary>What the game changed since its last session started. False when it was never played.</summary>
    public async Task<bool> DetectAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        var last = (await _playSessions.GetForGameAsync(gameId, cancellationToken).ConfigureAwait(false)).Select(s => (DateTimeOffset?)s.StartedAt).Max();
        if (last is null)
        {
            return false;
        }

        await FlushRegistryAsync(gameId, cancellationToken).ConfigureAwait(false);
        await DetectAsync(gameId, last.Value, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>After a session: looks for saves, and backs up the confirmed ones when they changed.</summary>
    public async Task AfterSessionAsync(Guid gameId, DateTimeOffset startedAt, CancellationToken cancellationToken = default)
    {
        await FlushRegistryAsync(gameId, cancellationToken).ConfigureAwait(false);
        var stored = await DetectAsync(gameId, startedAt, cancellationToken).ConfigureAwait(false);
        if (stored.Locations.Count > 0)
        {
            if (_settings.Current.Saves.AutoBackup)
            {
                await BackupAsync(gameId, SaveBackupTrigger.Automatic, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (!stored.Announced && stored.Candidates.Any(c => c.Recommended))
        {
            var title = await LockedAsync(gameId, (game, _, current) =>
            {
                Write(gameId, current with { Announced = true });
                return game.Title;
            }, cancellationToken).ConfigureAwait(false);
            Found?.Invoke(this, new SaveNotice(gameId, title));
        }
    }

    /// <summary>Adds a folder the user picked.</summary>
    /// <exception cref="SaveException">The folder holds much more than saves.</exception>
    public Task AddFolderAsync(Guid gameId, string directory, CancellationToken cancellationToken = default) =>
        LockedAsync(gameId, (game, roots, stored) =>
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (new[] { roots.Game, roots.User, home, _root }.Any(d => d is { Length: > 0 } && SaveRoots.IsInside(d, directory)))
            {
                throw new SaveException(LocalizableText.Of("Saves.Error.TooBroad", ("path", directory)));
            }

            return Confirm(game, stored, roots.Locate(directory));
        }, cancellationToken, changes: true);

    /// <summary>Adds a registry key the user typed or chose.</summary>
    /// <exception cref="SaveException">Not a key of a game, or there is no such key.</exception>
    public async Task AddRegistryKeyAsync(Guid gameId, string key, CancellationToken cancellationToken = default)
    {
        await FlushRegistryAsync(gameId, cancellationToken).ConfigureAwait(false);
        await LockedAsync(gameId, (game, roots, stored) =>
        {
            var path = SaveRegistry.Normalize(key) ?? throw new SaveException(LocalizableText.Of("Saves.Error.RegistryKey", ("key", key)));
            if (roots.RegistryFile is not { } file)
            {
                throw new SaveException(LocalizableText.Of("Saves.Error.NoPrefix"));
            }

            return SaveRegistry.Count(file, path) > 0
                ? Confirm(game, stored, new SaveLocation(SaveRoot.Registry, path))
                : throw new SaveException(LocalizableText.Of("Saves.Error.RegistryKeyMissing", ("key", path)));
        }, cancellationToken, changes: true).ConfigureAwait(false);
    }

    /// <summary>The keys of programs in the game's prefix, for the user to choose from.</summary>
    public Task<IReadOnlyList<string>> RegistryKeysAsync(Guid gameId, CancellationToken cancellationToken = default) =>
        LockedAsync(gameId, (_, roots, _) => roots.RegistryFile is { } file ? SaveRegistry.Programs(file) : [], cancellationToken);

    /// <summary>Confirms that a candidate holds saves.</summary>
    public Task ConfirmAsync(Guid gameId, SaveLocation location, CancellationToken cancellationToken = default) =>
        LockedAsync(gameId, (game, _, stored) => Confirm(game, stored, location), cancellationToken, changes: true);

    /// <summary>The candidate holds no saves; it is not offered again.</summary>
    public Task IgnoreAsync(Guid gameId, SaveLocation location, CancellationToken cancellationToken = default) =>
        LockedAsync(gameId, (_, _, stored) => Write(gameId, stored with
        {
            Candidates = [.. stored.Candidates.Where(c => c.Location != location)],
            Ignored = [.. stored.Ignored.Where(l => l != location), location],
        }), cancellationToken, changes: true);

    /// <summary>Stops backing up a location; its files and backups stay.</summary>
    public Task RemoveAsync(Guid gameId, SaveLocation location, CancellationToken cancellationToken = default) =>
        LockedAsync(gameId, (_, _, stored) => Write(gameId, stored with { Locations = [.. stored.Locations.Where(l => l != location)] }), cancellationToken, changes: true);

    /// <returns>The new backup; null when there is nothing to back up or nothing changed since the newest one.</returns>
    public async Task<SaveBackup?> BackupAsync(Guid gameId, SaveBackupTrigger trigger, CancellationToken cancellationToken = default)
    {
        // After a session this has been done; right after leaving the game by hand it may be needed.
        if (Read(gameId).Locations.Any(l => l.Root == SaveRoot.Registry))
        {
            await FlushRegistryAsync(gameId, cancellationToken).ConfigureAwait(false);
        }

        return await LockedAsync(gameId, (game, roots, stored) =>
        {
            var backup = Create(game, roots, stored.Locations, trigger, Backups(gameId).Take(1), cancellationToken);
            Prune(game);
            return backup;
        }, cancellationToken, changes: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a backup's files back after backing up the current ones. Saves made since are kept
    /// unless the backup has a file of the same name. Only confirmed locations are written to.
    /// </summary>
    /// <exception cref="SaveException">The game is running, or its prefix does not exist.</exception>
    public async Task<SaveRestoreResult> RestoreAsync(Guid gameId, SaveBackup backup, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(backup);
        var usesRegistry = backup.Info.Locations.Any(l => l.Root == SaveRoot.Registry);
        var prefix = usesRegistry ? await PrefixOfAsync(gameId, cancellationToken).ConfigureAwait(false) : null;
        if (usesRegistry && _sessions.GetActive(gameId) is null)
        {
            await FlushRegistryAsync(gameId, cancellationToken).ConfigureAwait(false);
        }

        return await LockedAsync(gameId, (game, roots, stored) =>
        {
            if (_sessions.GetActive(gameId) is not null)
            {
                throw new SaveException(LocalizableText.Of("Saves.Error.Running", ("title", game.Title)));
            }

            if ((roots.User is null && backup.Info.Locations.Any(l => l.Root == SaveRoot.User)) || (usesRegistry && (roots.RegistryFile is null || prefix is null || _registry is null)))
            {
                throw new SaveException(LocalizableText.Of("Saves.Error.NoPrefix"));
            }

            var staging = Path.Combine(DirectoryOf(gameId), ".restore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                // Everything is unpacked (and checked) first, so a damaged archive changes nothing.
                var (files, registry, skipped) = Unpack(backup, roots, stored.Locations, staging, cancellationToken);
                Create(game, roots, stored.Locations, SaveBackupTrigger.BeforeRestore, Backups(gameId), cancellationToken);

                // First what can fail: Wine has to run for it. This is a background thread of its own.
                foreach (var file in registry)
                {
                    _registry!.ImportAsync(prefix!, file, cancellationToken).GetAwaiter().GetResult();
                }

                foreach (var (source, target) in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var temporary = target + ".vintner-restore";
                    File.Copy(source, temporary, overwrite: true);
                    File.Move(temporary, target, overwrite: true);
                }

                var restored = files.Count + registry.Count;
                LogRestored(game.Title, backup.Path, restored, skipped);
                return new SaveRestoreResult(restored, skipped);
            }
            finally
            {
                Directory.Delete(staging, recursive: true);
            }
        }, cancellationToken, changes: true).ConfigureAwait(false);
    }

    public Task DeleteAsync(Guid gameId, SaveBackup backup, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(backup);
        return LockedAsync(gameId, (game, _, _) =>
        {
            if (!SaveRoots.IsInside(backup.Path, DirectoryOf(gameId)))
            {
                throw new InvalidOperationException($"Refusing to delete {backup.Path}.");
            }

            File.Delete(backup.Path);
            LogDeleted(game.Title, backup.Path);
            return true;
        }, cancellationToken, changes: true);
    }

    /// <summary>
    /// Takes in a backup from elsewhere, e.g. of the same game before it was removed. Its locations
    /// in the game and its prefix are confirmed too; other folders have to be added by the user.
    /// </summary>
    public Task ImportAsync(Guid gameId, string archive, CancellationToken cancellationToken = default) =>
        LockedAsync(gameId, (game, roots, stored) =>
        {
            SaveBackupInfo info;
            try
            {
                info = ReadInfo(archive) ?? throw new InvalidDataException(InfoEntry);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                throw new SaveException(LocalizableText.Of("Saves.Error.NotABackup", ("file", Path.GetFileName(archive))), ex);
            }

            var target = NewPath(gameId);
            File.Copy(archive, target);
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Update))
            {
                zip.GetEntry(InfoEntry)!.Delete();
                WriteInfo(zip, info with { Trigger = SaveBackupTrigger.Imported });
            }

            var usable = info.Locations.Where(l => l.Root == SaveRoot.Game || (l.Root == SaveRoot.User && (roots.InPrefix || game.Kind == GameKind.Translated))
                                                                              || (l.Root == SaveRoot.Registry && SaveRegistry.IsAllowed(l.Path)))
                .Where(l => !roots.IsWholeRoot(l));
            Write(gameId, stored with { Locations = [.. stored.Locations.Union(usable)] });
            LogImported(game.Title, archive);
            return true;
        }, cancellationToken, changes: true);

    private void OnSessionEnded(object? sender, SessionEndedEventArgs e)
    {
        if (e.Session is { } session)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await AfterSessionAsync(e.GameId, session.StartedAt).ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    // Vintner is closing.
                }
                catch (Exception ex)
                {
                    var title = session.GameId.ToString();
                    try
                    {
                        title = (await _library.GetAsync(e.GameId).ConfigureAwait(false))?.Title ?? title;
                    }
                    catch (Exception lookup) when (lookup is not OutOfMemoryException)
                    {
                        // The original problem is the one to report.
                    }

                    LogAutomaticFailed(ex, title);
                    Failed?.Invoke(this, new SaveNotice(e.GameId, title, ex));
                }
            });
        }
    }

    private Task<Stored> DetectAsync(Guid gameId, DateTimeOffset since, CancellationToken cancellationToken) =>
        LockedAsync(gameId, (game, roots, stored) =>
        {
            var found = SaveScanner.Scan(roots, since, cancellationToken)
                .Where(c => !stored.Ignored.Contains(c.Location) && !stored.Locations.Any(l => IsCovered(roots, c.Location, l)))
                .ToList();
            var paths = string.Join(", ", found.Select(c => c.Location));
            LogDetected(game.Title, found.Count, paths);
            return Write(gameId, stored with
            {
                Candidates = [.. stored.Candidates.Where(c => found.All(f => f.Location != c.Location)), .. found],
            });
        }, cancellationToken, changes: true);

    private static bool IsCovered(SaveRoots roots, SaveLocation candidate, SaveLocation by) =>
        candidate == by
        || (candidate.Root == SaveRoot.Registry && by.Root == SaveRoot.Registry && SaveRegistry.IsInside(candidate.Path, by.Path))
        || (by.Pattern is null && roots.Resolve(candidate) is { } path && roots.Covers(by, path));

    private Stored Confirm(Game game, Stored stored, SaveLocation location)
    {
        LogConfirmed(game.Title, location);
        return Write(game.Id, stored with
        {
            Locations = [.. stored.Locations.Where(l => l != location), location],
            Candidates = [.. stored.Candidates.Where(c => c.Location != location)],
            Ignored = [.. stored.Ignored.Where(l => l != location)],
        });
    }

    private async Task<Prefix?> PrefixOfAsync(Guid gameId, CancellationToken cancellationToken) =>
        await _library.GetAsync(gameId, cancellationToken).ConfigureAwait(false) is { PrefixId: { } id }
            ? await _prefixes.GetAsync(id, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>Wine writes the registry to its files only some time after a game has closed.</summary>
    private async Task FlushRegistryAsync(Guid gameId, CancellationToken cancellationToken)
    {
        if (_registry is not null && await PrefixOfAsync(gameId, cancellationToken).ConfigureAwait(false) is { } prefix && PrefixLayout.IsInitialized(prefix.Path))
        {
            await _registry.FlushAsync(prefix, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <param name="same">No new backup is made when one of these has the same contents.</param>
    private SaveBackup? Create(
        Game game, SaveRoots roots, IReadOnlyList<SaveLocation> locations, SaveBackupTrigger trigger, IEnumerable<SaveBackup> same, CancellationToken cancellationToken)
    {
        var exported = Path.Combine(DirectoryOf(game.Id), ".registry-" + Guid.NewGuid().ToString("N"));
        try
        {
            return Create(game, roots, locations, trigger, same, exported, cancellationToken);
        }
        finally
        {
            if (Directory.Exists(exported))
            {
                Directory.Delete(exported, recursive: true);
            }
        }
    }

    private SaveBackup? Create(
        Game game, SaveRoots roots, IReadOnlyList<SaveLocation> locations, SaveBackupTrigger trigger, IEnumerable<SaveBackup> same, string exported, CancellationToken cancellationToken)
    {
        var files = locations.SelectMany((l, i) => roots.Files(l).Select(f => (Entry: $"files/{i}/{f.Relative}", Key: $"{l.Root}:{l.Path}/{f.Relative}", f.HostPath))).ToList();

        foreach (var (location, i) in locations.Select((l, i) => (l, i)).Where(l => l.l.Root == SaveRoot.Registry))
        {
            if (roots.RegistryFile is { } registry && SaveRegistry.Export(registry, location.Path) is { } text)
            {
                Directory.CreateDirectory(exported);
                var file = Path.Combine(exported, i.ToString(CultureInfo.InvariantCulture));
                RegFile.Write(file, text);
                files.Add(($"files/{i}/{RegistryEntry}", $"{location.Root}:{location.Path}", file));
            }
        }

        // Nothing there (a deleted prefix, an unmounted drive): an empty backup would only push out real ones.
        if (files.Count == 0)
        {
            return null;
        }

        var fingerprint = Fingerprint(files.Select(f => (f.Key, f.HostPath)), cancellationToken);
        if (same.Any(b => b.Info.Fingerprint == fingerprint))
        {
            return null;
        }

        var info = new SaveBackupInfo
        {
            Title = game.Title,
            CreatedAt = _time.GetUtcNow(),
            Trigger = trigger,
            Files = files.Count,
            Fingerprint = fingerprint,
            Locations = locations,
        };
        var path = NewPath(game.Id);
        var partial = path + ".part";
        try
        {
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = zip.CreateEntry(file.Entry);
                    var modified = File.GetLastWriteTime(file.HostPath);
                    entry.LastWriteTime = modified.Year is >= 1980 and <= 2107 ? modified : DateTime.Now;
                    using var target = entry.Open();
                    using var source = OpenShared(file.HostPath);
                    source.CopyTo(target);
                }

                WriteInfo(zip, info);
            }

            File.Move(partial, path);
        }
        catch
        {
            File.Delete(partial);
            throw;
        }

        LogBackedUp(game.Title, trigger, files.Count, path);
        return new SaveBackup(path, new FileInfo(path).Length, info);
    }

    private static string Fingerprint(IEnumerable<(string Key, string Path)> files, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (key, path) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = OpenShared(path);
            hash.AppendData(Encoding.UTF8.GetBytes(key + "\0"));
            hash.AppendData(SHA256.HashData(stream));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static (List<(string Source, string Target)> Files, List<string> Registry, int Skipped) Unpack(
        SaveBackup backup, SaveRoots roots, IReadOnlyList<SaveLocation> confirmed, string staging, CancellationToken cancellationToken)
    {
        var files = new List<(string, string)>();
        var registry = new List<string>();
        var skipped = 0;
        try
        {
            using var zip = ZipFile.OpenRead(backup.Path);
            foreach (var entry in zip.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.FullName.Split('/', 3) is not ["files", var number, { Length: > 0 } relative] || entry.Name.Length == 0)
                {
                    continue;
                }

                if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= backup.Info.Locations.Count)
                {
                    skipped++;
                    continue;
                }

                if (backup.Info.Locations[index] is { Root: SaveRoot.Registry } key)
                {
                    var file = Path.Combine(staging, $"registry-{registry.Count}.reg");
                    entry.ExtractToFile(file);
                    var text = File.ReadAllText(file);
                    if (relative == RegistryEntry && confirmed.Any(l => l.Root == SaveRoot.Registry && SaveRegistry.IsInside(key.Path, l.Path))
                                                  && SaveRegistry.OnlyTouches(text, key.Path))
                    {
                        RegFile.Write(file, text); // exactly what was checked, whatever its encoding was
                        registry.Add(file);
                    }
                    else
                    {
                        File.Delete(file);
                        skipped++;
                    }

                    continue;
                }

                if (roots.Resolve(backup.Info.Locations[index]) is not { } directory
                    || SaveRoots.Inside(directory, relative) is not { } target
                    || !confirmed.Any(l => roots.Covers(l, target)))
                {
                    skipped++;
                    continue;
                }

                var source = Path.Combine(staging, files.Count.ToString(CultureInfo.InvariantCulture));
                entry.ExtractToFile(source);
                files.Add((source, target));
            }
        }
        catch (InvalidDataException ex)
        {
            throw new SaveException(LocalizableText.Of("Saves.Error.NotABackup", ("file", Path.GetFileName(backup.Path))), ex);
        }

        return (files, registry, skipped);
    }

    /// <summary>Keeps the newest automatic backups; the user's own are never removed.</summary>
    private void Prune(Game game)
    {
        var keep = Math.Max(1, _settings.Current.Saves.KeepAutomatic);
        foreach (var old in Backups(game.Id).Where(b => b.Info.Trigger is SaveBackupTrigger.Automatic or SaveBackupTrigger.BeforeRestore).Skip(keep))
        {
            File.Delete(old.Path);
            LogDeleted(game.Title, old.Path);
        }
    }

    private IEnumerable<string> BackupFiles(Guid gameId) =>
        Directory.Exists(DirectoryOf(gameId)) ? Directory.EnumerateFiles(DirectoryOf(gameId), "*.zip") : [];

    /// <summary>Newest first; unreadable archives are left out.</summary>
    private List<SaveBackup> Backups(Guid gameId)
    {
        var backups = new List<SaveBackup>();
        foreach (var file in BackupFiles(gameId))
        {
            try
            {
                if (ReadInfo(file) is { } info)
                {
                    backups.Add(new SaveBackup(file, new FileInfo(file).Length, info));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
            {
                LogUnreadable(ex, file);
            }
        }

        return [.. backups.OrderByDescending(b => b.Info.CreatedAt).ThenByDescending(b => b.Path, StringComparer.Ordinal)];
    }

    private static SaveBackupInfo? ReadInfo(string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        using var stream = zip.GetEntry(InfoEntry)?.Open();
        return stream is null ? null : JsonSerializer.Deserialize<SaveBackupInfo>(stream, Json);
    }

    private static void WriteInfo(ZipArchive zip, SaveBackupInfo info)
    {
        using var stream = zip.CreateEntry(InfoEntry).Open();
        JsonSerializer.Serialize(stream, info, Json);
    }

    private string NewPath(Guid gameId)
    {
        var directory = DirectoryOf(gameId);
        Directory.CreateDirectory(directory);
        var name = _time.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, name + ".zip");
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(directory, $"{name}-{i}.zip");
        }

        return path;
    }

    private async Task<SaveRoots> RootsAsync(Game game, CancellationToken cancellationToken)
    {
        if (game.PrefixId is { } id && await _prefixes.GetAsync(id, cancellationToken).ConfigureAwait(false) is { } prefix)
        {
            return new SaveRoots(game.InstallDirectory, PrefixLayout.UserDirectory(PrefixLayout.DriveC(prefix.Path)), InPrefix: true)
            {
                RegistryFile = PrefixLayout.WinePrefix(prefix.Path) is { } wine ? Path.Combine(wine, "user.reg") : null,
            };
        }

        var home = game.Kind == GameKind.Native || OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : null;
        return new SaveRoots(game.InstallDirectory, home, InPrefix: false);
    }

    private Stored Read(Guid gameId)
    {
        var path = Path.Combine(DirectoryOf(gameId), StateFile);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(path), Json) ?? new Stored() : new Stored();
        }
        catch (JsonException ex)
        {
            LogUnreadable(ex, path);
            File.Move(path, path + ".corrupt", overwrite: true);
            return new Stored();
        }
    }

    private Stored Write(Guid gameId, Stored stored)
    {
        var path = Path.Combine(DirectoryOf(gameId), StateFile);
        Directory.CreateDirectory(DirectoryOf(gameId));
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(stored, Json));
        File.Move(path + ".tmp", path, overwrite: true);
        return stored;
    }

    /// <summary>One operation at a time, on a background thread.</summary>
    private async Task<T> LockedAsync<T>(Guid gameId, Func<Game, SaveRoots, Stored, T> work, CancellationToken cancellationToken, bool changes = false)
    {
        var game = await _library.GetAsync(gameId, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException($"No game {gameId}.");
        var roots = await RootsAsync(game, cancellationToken).ConfigureAwait(false);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        T result;
        try
        {
            result = await Task.Run(() => work(game, roots, Read(gameId)), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }

        if (changes)
        {
            Changed?.Invoke(this, gameId);
        }

        return result;
    }

    private sealed record Stored
    {
        public IReadOnlyList<SaveLocation> Locations { get; init; } = [];

        public IReadOnlyList<SaveCandidate> Candidates { get; init; } = [];

        public IReadOnlyList<SaveLocation> Ignored { get; init; } = [];

        /// <summary>The user was told about the candidates.</summary>
        public bool Announced { get; init; }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 saves: {Count} new candidate locations {Paths}")]
    private partial void LogDetected(string title, int count, string paths);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 save location confirmed: {Location}")]
    private partial void LogConfirmed(string title, SaveLocation location);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 saves backed up ({Trigger}): {Files} files to {Path}")]
    private partial void LogBackedUp(string title, SaveBackupTrigger trigger, int files, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 saves restored from {Path}: {Files} files, {Skipped} skipped")]
    private partial void LogRestored(string title, string path, int files, int skipped);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 save backup imported from {Path}")]
    private partial void LogImported(string title, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 save backup deleted: {Path}")]
    private partial void LogDeleted(string title, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "「{Title}」 automatic save backup failed")]
    private partial void LogAutomaticFailed(Exception exception, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read {Path}")]
    private partial void LogUnreadable(Exception exception, string path);
}
