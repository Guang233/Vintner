using System.Globalization;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;

namespace Vintner.Core.Steam;

/// <summary>Where to look for Steam and how to start it on this platform.</summary>
/// <param name="RootCandidates">Possible Steam roots, most likely first.</param>
/// <param name="IsWindows">Windows: apps are started through the shell's <c>steam://</c> handler.</param>
/// <param name="FindProgram">Finds a program in PATH.</param>
public sealed record SteamEnvironment(IReadOnlyList<string> RootCandidates, bool IsWindows, Func<string, string?> FindProgram);

/// <summary>How a Steam library entry is treated (docs/modules/07-steam.md §2.1).</summary>
public enum SteamAppCategory
{
    Game,

    /// <summary>Applications, soundtracks, videos: listed on request, never imported automatically.</summary>
    Other,

    /// <summary>Proton, Steam Linux Runtime, redistributables: never listed.</summary>
    Tool,
}

/// <summary>An app installed in a Steam library.</summary>
public sealed record SteamLibraryApp(SteamAppManifest Manifest, SteamInstall Install, SteamAppCategory Category, string? Type, string Title)
{
    public int AppId => Manifest.AppId;
}

public sealed record SteamScanResult(IReadOnlyList<SteamInstall> Installs, IReadOnlyList<SteamAccount> Accounts, IReadOnlyList<SteamLibraryApp> Apps)
{
    public static SteamScanResult Empty { get; } = new([], [], []);
}

public sealed record SteamSyncResult(int Imported, int NewAvailable, int Uninstalled, int Restored, int EstimatedSessions);

/// <summary>
/// Steam integration: locating Steam, importing installed games, keeping their installed state
/// in sync and reading Steam's play time (docs/modules/07-steam.md). Steam files are read-only.
/// </summary>
public sealed partial class SteamService : ISteamLaunchProvider, IDisposable
{
    /// <summary>Known tool app ids (Proton, Steam Linux Runtime, redistributables).</summary>
    private static readonly HashSet<int> ToolAppIds =
    [
        228980, // Steamworks Common Redistributables
        1070560, 1391110, 1628350, 4183110, // Steam Linux Runtime 1.0 / 2.0 / 3.0 / 4.0
        1493710, 2180100, // Proton Experimental / Hotfix
        1826330, 1161040, // Proton EasyAntiCheat / BattlEye Runtime
        858280, 930400, 961940, 996510, 1054830, 1113280, 1245040, 1420170, 1580130, 1887720, 2348590, 2805730, 3658110,
    ];

    private static readonly string[] ToolNamePrefixes = ["Proton ", "Steam Linux Runtime", "Steamworks Common", "SteamVR"];

    private readonly LibraryService _library;
    private readonly IPlaySessionRepository _sessions;
    private readonly ISteamPlaytimeRepository _snapshots;
    private readonly ISettingsService _settings;
    private readonly MetadataService _metadata;
    private readonly SteamEnvironment _environment;
    private readonly TimeProvider _time;
    private readonly ILogger<SteamService> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly SemaphoreSlim _captureLock = new(1, 1);
    private SteamScanResult? _lastScan;

    public SteamService(
        LibraryService library,
        IPlaySessionRepository sessions,
        ISteamPlaytimeRepository snapshots,
        ISettingsService settings,
        MetadataService metadata,
        SteamEnvironment environment,
        TimeProvider time,
        ILogger<SteamService> logger)
    {
        _library = library;
        _sessions = sessions;
        _snapshots = snapshots;
        _settings = settings;
        _metadata = metadata;
        _environment = environment;
        _time = time;
        _logger = logger;
    }

    public void Dispose()
    {
        _syncLock.Dispose();
        _captureLock.Dispose();
    }

    /// <summary>Raised after a scan or sync finished (on a background thread).</summary>
    public event EventHandler<SteamScanResult>? Scanned;

    /// <summary>The result of the last scan, if any.</summary>
    public SteamScanResult? LastScan => _lastScan;

    public static bool IsTool(int appId, string name, string? type) =>
        ToolAppIds.Contains(appId)
        || type is "tool" or "config"
        || ToolNamePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
        || name.Equals("Proton", StringComparison.OrdinalIgnoreCase);

    public static SteamAppCategory Categorize(int appId, string name, string? type)
    {
        if (IsTool(appId, name, type))
        {
            return SteamAppCategory.Tool;
        }

        return type is null or "game" or "demo" or "beta" or "mod" ? SteamAppCategory.Game : SteamAppCategory.Other;
    }

    /// <summary>Finds Steam installations, accounts and installed apps (tools excluded).</summary>
    public Task<SteamScanResult> ScanAsync(CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                var result = Scan(cancellationToken);
                _lastScan = result;
                Scanned?.Invoke(this, result);
                return result;
            },
            cancellationToken);

    private SteamScanResult Scan(CancellationToken cancellationToken)
    {
        var installs = FindInstalls();
        var accounts = new List<SteamAccount>();
        var apps = new List<SteamLibraryApp>();
        var seen = new HashSet<int>();
        foreach (var install in installs)
        {
            accounts.AddRange(SteamFiles.ReadAccounts(install.Root).Where(a => accounts.All(x => x.SteamId64 != a.SteamId64)));
            var manifests = SteamLocator.LibraryFolders(install.Root)
                .SelectMany(SteamFiles.ReadManifests)
                .Where(m => seen.Add(m.AppId))
                .ToList();
            cancellationToken.ThrowIfCancellationRequested();
            var info = SteamAppInfoReader.Read(install.Root, manifests.Select(m => m.AppId).ToHashSet());
            foreach (var manifest in manifests)
            {
                var appInfo = info.GetValueOrDefault(manifest.AppId);
                var category = Categorize(manifest.AppId, manifest.Name, appInfo?.Type);
                if (category == SteamAppCategory.Tool)
                {
                    continue;
                }

                var title = appInfo?.NameFor(_metadata.InterfaceLanguage) is { Length: > 0 } localized ? localized : manifest.Name;
                apps.Add(new SteamLibraryApp(manifest, install, category, appInfo?.Type, title.Trim()));
            }
        }

        LogScanned(installs.Count, apps.Count);
        return new SteamScanResult(installs, accounts, apps.OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    private IReadOnlyList<SteamInstall> FindInstalls()
    {
        var candidates = new List<string>();
        if (_settings.Current.Steam.CustomRoot is { Length: > 0 } custom)
        {
            candidates.Add(custom);
        }

        candidates.AddRange(_environment.RootCandidates);
        return SteamLocator.FindInstalls(candidates, _environment.IsWindows);
    }

    /// <summary>Imports apps as <see cref="GameKind.Steam"/> games; already imported ones are skipped.</summary>
    public async Task<IReadOnlyList<Game>> ImportAsync(IEnumerable<SteamLibraryApp> apps, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(apps);
        var existing = (await _library.GetAllAsync(cancellationToken).ConfigureAwait(false))
            .Where(g => g.SteamAppId is not null)
            .Select(g => g.SteamAppId!.Value)
            .ToHashSet();
        var imported = new List<Game>();
        foreach (var app in apps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!existing.Add(app.AppId))
            {
                continue;
            }

            var game = CreateGame(app);
            await UseLocalArtworkAsync(game, app, cancellationToken).ConfigureAwait(false);
            await _library.AddAsync(game, cancellationToken).ConfigureAwait(false);
            imported.Add(game);
        }

        if (imported.Count > 0)
        {
            LogImported(imported.Count);

            // The first snapshot is the baseline: play time before the import has no dates.
            await CapturePlaytimeAsync(cancellationToken).ConfigureAwait(false);
        }

        return imported;
    }

    private Game CreateGame(SteamLibraryApp app)
    {
        var game = new Game
        {
            Kind = GameKind.Steam,
            Title = app.Title,
            SteamAppId = app.AppId,
            InstallDirectory = app.Manifest.InstallDirectory,
            IsInstalled = true,
            AddedAt = _time.GetUtcNow(),
        };
        game.LaunchProfiles.Add(new LaunchProfile
        {
            GameId = game.Id,
            Name = "Steam",
            IsDefault = true,
            Executable = RunGameUri(app.AppId),
        });
        return game;
    }

    private async Task UseLocalArtworkAsync(Game game, SteamLibraryApp app, CancellationToken cancellationToken)
    {
        var art = SteamFiles.FindLocalArtwork(app.Install.Root, app.AppId, SteamLanguage.FromCulture(_metadata.InterfaceLanguage));
        foreach (var (kind, path) in new[] { (MediaKind.Cover, art.Cover), (MediaKind.Hero, art.Hero), (MediaKind.Logo, art.Logo) })
        {
            if (path is null)
            {
                continue;
            }

            try
            {
                await _metadata.UseLocalArtworkAsync(game, kind, path, "SteamLocal", cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogArtworkFailed(ex, app.AppId);
            }
        }
    }

    /// <summary>Removes every imported Steam game from the library (their sessions are deleted too).</summary>
    public async Task<int> RemoveAllAsync(CancellationToken cancellationToken = default)
    {
        var games = (await _library.GetAllAsync(cancellationToken).ConfigureAwait(false)).Where(g => g.Kind == GameKind.Steam).ToList();
        foreach (var game in games)
        {
            await _library.DeleteAsync(game.Id, deleteFiles: false, cancellationToken).ConfigureAwait(false);
        }

        return games.Count;
    }

    /// <summary>
    /// Re-scans Steam: marks missing games as not installed (and back), imports new games when
    /// enabled and records Steam's play time (docs/modules/07-steam.md §3.3, §5).
    /// </summary>
    public async Task<SteamSyncResult> SyncAsync(CancellationToken cancellationToken = default)
    {
        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var scan = await ScanAsync(cancellationToken).ConfigureAwait(false);
            if (scan.Installs.Count == 0)
            {
                return new SteamSyncResult(0, 0, 0, 0, 0);
            }

            var byAppId = scan.Apps.ToDictionary(a => a.AppId);
            var games = (await _library.GetAllAsync(cancellationToken).ConfigureAwait(false)).Where(g => g.Kind == GameKind.Steam && g.SteamAppId is not null).ToList();
            int uninstalled = 0, restored = 0;
            foreach (var game in games)
            {
                var app = byAppId.GetValueOrDefault(game.SteamAppId!.Value);
                var installed = app is not null;
                var directory = app?.Manifest.InstallDirectory ?? game.InstallDirectory;
                if (installed == game.IsInstalled && directory == game.InstallDirectory)
                {
                    continue;
                }

                if (installed && !game.IsInstalled)
                {
                    restored++;
                }
                else if (!installed && game.IsInstalled)
                {
                    uninstalled++;
                }

                game.IsInstalled = installed;
                game.InstallDirectory = directory;
                await _library.UpdateAsync(game, cancellationToken).ConfigureAwait(false);
            }

            var known = games.Select(g => g.SteamAppId!.Value).ToHashSet();
            var fresh = scan.Apps.Where(a => a.Category == SteamAppCategory.Game && !known.Contains(a.AppId)).ToList();
            var imported = 0;
            if (_settings.Current.Steam.AutoImportNew && fresh.Count > 0)
            {
                imported = (await ImportAsync(fresh, cancellationToken).ConfigureAwait(false)).Count;
            }

            var estimated = await CapturePlaytimeAsync(cancellationToken).ConfigureAwait(false);
            var result = new SteamSyncResult(imported, fresh.Count - imported, uninstalled, restored, estimated);
            LogSynced(result.Imported, result.NewAvailable, result.Uninstalled, result.Restored, result.EstimatedSessions);
            return result;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    /// <summary>
    /// Reads Steam's play time for imported games, stores changed values as snapshots and adds
    /// estimated sessions for play time Vintner did not see (docs/modules/07-steam.md §5.2).
    /// </summary>
    /// <returns>The number of estimated sessions added.</returns>
    public async Task<int> CapturePlaytimeAsync(CancellationToken cancellationToken = default)
    {
        await _captureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CaptureCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _captureLock.Release();
        }
    }

    /// <summary>
    /// Captures Steam's play time again shortly after a Steam game launched from Vintner ended,
    /// so the Steam total stays current.
    /// </summary>
    public void AttachTo(Tracking.GameSessionService sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        sessions.SessionEnded += (_, e) => _ = CaptureAfterSessionAsync(e.GameId);
    }

    private async Task CaptureAfterSessionAsync(Guid gameId)
    {
        try
        {
            var game = await _library.GetAsync(gameId).ConfigureAwait(false);
            if (game?.Kind != GameKind.Steam)
            {
                return;
            }

            // Steam updates localconfig.vdf a little after the game exits.
            await Task.Delay(TimeSpan.FromSeconds(15), _time).ConfigureAwait(false);
            await CapturePlaytimeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            LogCaptureFailed(ex);
        }
    }

    private async Task<int> CaptureCoreAsync(CancellationToken cancellationToken)
    {
        var installs = _lastScan?.Installs ?? FindInstalls();
        var readings = new Dictionary<long, IReadOnlyDictionary<int, SteamPlaytime>>();
        foreach (var install in installs)
        {
            foreach (var account in SteamFiles.ReadAccounts(install.Root))
            {
                if (!readings.ContainsKey(account.AccountId) && SteamFiles.ReadPlaytime(install.Root, account.AccountId) is { } playtime)
                {
                    readings[account.AccountId] = playtime;
                }
            }
        }

        if (readings.Count == 0)
        {
            return 0;
        }

        var now = _time.GetUtcNow();
        var latest = (await _snapshots.GetLatestAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(s => (s.AccountId, s.AppId));
        var games = (await _library.GetAllAsync(cancellationToken).ConfigureAwait(false)).Where(g => g.Kind == GameKind.Steam && g.SteamAppId is not null).ToList();
        var added = new List<SteamPlaytimeSnapshot>();
        var estimates = new List<PlaySession>();
        foreach (var game in games)
        {
            var appId = game.SteamAppId!.Value;
            int? total = null;
            DateTimeOffset? lastPlayed = null;
            IReadOnlyList<PlaySession>? sessions = null;
            foreach (var (accountId, playtime) in readings)
            {
                if (!playtime.TryGetValue(appId, out var current))
                {
                    continue;
                }

                total = (total ?? 0) + current.Minutes;
                lastPlayed = current.LastPlayed > lastPlayed || lastPlayed is null ? current.LastPlayed : lastPlayed;
                var previous = latest.GetValueOrDefault((accountId, appId));
                if (previous is not null && previous.TotalMinutes == current.Minutes && previous.LastPlayed == current.LastPlayed)
                {
                    continue;
                }

                if (previous is not null)
                {
                    sessions ??= await _sessions.GetForGameAsync(game.Id, cancellationToken).ConfigureAwait(false);
                    if (SteamPlaytimeRules.EstimateMissingSession(game.Id, previous, current, sessions, now) is { } estimate)
                    {
                        estimates.Add(estimate);
                    }
                }

                added.Add(new SteamPlaytimeSnapshot
                {
                    AccountId = accountId,
                    AppId = appId,
                    TotalMinutes = current.Minutes,
                    LastPlayed = current.LastPlayed,
                    CapturedAt = now,
                });
            }

            var started = game.Status == PlayStatus.NotStarted && total > 0;
            if (total != game.SteamPlaytimeMinutes || lastPlayed != game.SteamLastPlayedAt || started)
            {
                game.SteamPlaytimeMinutes = total;
                game.SteamLastPlayedAt = lastPlayed;
                if (started)
                {
                    game.Status = PlayStatus.Playing;
                }

                await _library.UpdateAsync(game, cancellationToken).ConfigureAwait(false);
            }
        }

        if (added.Count > 0)
        {
            await _snapshots.AddAsync(added, cancellationToken).ConfigureAwait(false);
        }

        foreach (var estimate in estimates)
        {
            await _sessions.CompleteAsync(estimate, cancellationToken).ConfigureAwait(false);
            await _library.RefreshAsync(estimate.GameId, cancellationToken).ConfigureAwait(false);
            LogEstimated(estimate.GameId, estimate.DurationSeconds);
        }

        return estimates.Count;
    }

    public static string RunGameUri(int appId) => "steam://rungameid/" + appId.ToString(CultureInfo.InvariantCulture);

    public static string DetailsUri(int appId) => "steam://nav/games/details/" + appId.ToString(CultureInfo.InvariantCulture);

    public static string InstallUri(int appId) => "steam://install/" + appId.ToString(CultureInfo.InvariantCulture);

    public static string StoreUrl(int appId) => "https://store.steampowered.com/app/" + appId.ToString(CultureInfo.InvariantCulture);

    public IReadOnlyList<string>? GetLaunchCommand(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.SteamAppId is not { } appId)
        {
            return null;
        }

        var installs = _lastScan?.Installs is { Count: > 0 } scanned ? scanned : FindInstalls();
        if (installs.Count == 0)
        {
            return null;
        }

        var install = installs.FirstOrDefault(i => SteamLocator.LibraryFolders(i.Root).Any(f => IsUnder(game.InstallDirectory, f))) ?? installs[0];
        return CommandFor(install.Kind, RunGameUri(appId), _environment.FindProgram);
    }

    /// <summary>The command that hands a <c>steam://</c> URI to the given Steam installation.</summary>
    public static IReadOnlyList<string> CommandFor(SteamInstallKind kind, string uri, Func<string, string?> findProgram)
    {
        ArgumentNullException.ThrowIfNull(findProgram);
        return kind switch
        {
            SteamInstallKind.Windows => [uri],
            SteamInstallKind.Flatpak => ["flatpak", "run", SteamLocator.FlatpakId, uri],
            SteamInstallKind.Snap => ["snap", "run", "steam", uri],
            _ => findProgram("steam") is { } steam ? [steam, uri] : ["xdg-open", uri],
        };
    }

    private static bool IsUnder(string path, string folder)
    {
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Steam scan: {Installs} installation(s), {Apps} app(s)")]
    private partial void LogScanned(int installs, int apps);

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported {Count} Steam game(s)")]
    private partial void LogImported(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Steam sync: imported {Imported}, new {New}, uninstalled {Uninstalled}, restored {Restored}, estimated sessions {Estimated}")]
    private partial void LogSynced(int imported, int @new, int uninstalled, int restored, int estimated);

    [LoggerMessage(Level = LogLevel.Information, Message = "Added an estimated Steam session of {Seconds}s to {GameId}")]
    private partial void LogEstimated(Guid gameId, long seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading Steam play time failed")]
    private partial void LogCaptureFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not copy Steam artwork of app {AppId}")]
    private partial void LogArtworkFailed(Exception exception, int appId);
}
