using System.Globalization;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;

namespace Vintner.Core.Metadata;

/// <summary>Names of fields that metadata may fill and the user may lock.</summary>
public static class MetadataFields
{
    public const string Title = nameof(Game.Title);
    public const string OriginalTitle = nameof(Game.OriginalTitle);
    public const string Description = nameof(Game.Description);
    public const string ReleaseDate = nameof(Game.ReleaseDate);
    public const string Developers = nameof(Game.Developers);
    public const string Publishers = nameof(Game.Publishers);
    public const string Tags = nameof(Game.Tags);
    public const string Cover = nameof(Game.Cover);
    public const string Hero = nameof(Game.Hero);
    public const string Logo = nameof(Game.Logo);

    public static string For(MediaKind kind) => kind switch
    {
        MediaKind.Cover => Cover,
        MediaKind.Hero => Hero,
        _ => Logo,
    };
}

/// <summary>
/// Finds, scores and applies metadata (docs/modules/06-metadata.md): automatic matching
/// after a game is added, manual matching, refresh, and artwork selection.
/// </summary>
public sealed partial class MetadataService : IDisposable
{
    private const int MaxTags = 15;

    private readonly IReadOnlyList<IMetadataProvider> _providers;
    private readonly IArtworkProvider? _artwork;
    private readonly LibraryService _library;
    private readonly IMetadataLinkRepository _links;
    private readonly IFileDownloader _downloader;
    private readonly ITaskQueue _tasks;
    private readonly ISettingsService _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<MetadataService> _logger;
    private readonly string _mediaRoot;
    private readonly SemaphoreSlim _concurrency = new(2);
    private readonly MetadataOptions _options;

    public MetadataService(
        IEnumerable<IMetadataProvider> providers,
        IEnumerable<IArtworkProvider> artwork,
        LibraryService library,
        IMetadataLinkRepository links,
        IFileDownloader downloader,
        ITaskQueue tasks,
        ISettingsService settings,
        IAppPaths paths,
        TimeProvider time,
        ILogger<MetadataService> logger,
        MetadataOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _options = options ?? new MetadataOptions();
        _providers = providers.ToList();
        _artwork = artwork.FirstOrDefault();
        _library = library;
        _links = links;
        _downloader = downloader;
        _tasks = tasks;
        _settings = settings;
        _time = time;
        _logger = logger;
        _mediaRoot = Path.Combine(paths.DataDirectory, "media");
    }

    public void Dispose() => _concurrency.Dispose();

    /// <summary>Language used for titles and descriptions (follows the UI culture).</summary>
    public string InterfaceLanguage => _options.Language;

    public IReadOnlyList<IMetadataProvider> Providers => _providers;

    /// <summary>
    /// Looks up metadata for newly added games (setting <c>Metadata.AutoFetch</c>) and removes
    /// downloaded images of deleted games. Called once at startup.
    /// </summary>
    public void AttachToLibrary()
    {
        _library.Changed += (_, change) =>
        {
            switch (change.Kind)
            {
                case LibraryChangeKind.Added when change.Game is { } game && _settings.Current.Metadata.AutoFetch:
                    EnqueueAutoMatch(game);
                    break;
                case LibraryChangeKind.Removed:
                    try
                    {
                        DeleteMedia(change.GameId);
                    }
                    catch (IOException)
                    {
                        // Best effort.
                    }

                    break;
            }
        };
    }

    public IMetadataProvider? Provider(MetadataProviderId id) => _providers.FirstOrDefault(p => p.Id == id);

    public bool HasArtworkProvider => _artwork?.IsAvailable == true;

    public string MediaDirectory(Guid gameId) => Path.Combine(_mediaRoot, gameId.ToString("N"));

    public static MetadataClues BuildClues(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var alternates = new List<string>();
        var dirName = Path.GetFileName(game.InstallDirectory.TrimEnd('/', '\\'));
        if (!string.IsNullOrWhiteSpace(dirName) && !string.Equals(dirName, game.Title, StringComparison.OrdinalIgnoreCase))
        {
            alternates.Add(dirName);
        }

        if (game.OriginalTitle is { Length: > 0 } original)
        {
            alternates.Add(original);
        }

        return new MetadataClues
        {
            Title = game.Title,
            AlternateNames = alternates,
            SteamAppId = game.SteamAppId ?? ReadSteamAppId(game.InstallDirectory),
            IsLikelyVisualNovel = VisualNovelHints.Detect(game.InstallDirectory, game.Title),
        };
    }

    /// <summary>Queues an automatic lookup (after adding a game, or "refresh all").</summary>
    public BackgroundTask EnqueueAutoMatch(Game game) =>
        _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.Metadata", ("title", game.Title)),
            Locks = ["metadata:" + game.Id],
            Work = ctx => AutoMatchAsync(game.Id, ctx),
        });

    /// <summary>Searches the providers for a game; candidates are scored and sorted.</summary>
    public async Task<IReadOnlyList<MetadataCandidate>> SearchAsync(
        Game game, string? query = null, MetadataProviderId? only = null, Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var clues = BuildClues(game);
        if (!string.IsNullOrWhiteSpace(query))
        {
            clues = clues with { Title = query.Trim(), AlternateNames = [] };
        }

        var providers = only is { } id
            ? _providers.Where(p => p.Id == id && p.IsAvailable).ToList()
            : Order(clues).Where(p => p.IsAvailable).ToList();

        var results = new List<MetadataCandidate>();

        // A pasted URL or id goes straight to its provider.
        if (query is not null)
        {
            foreach (var provider in providers)
            {
                if (provider.ParseId(query) is { } externalId
                    && await TryAsync(async () => await provider.GetDetailsAsync(externalId, cancellationToken).ConfigureAwait(false), provider, log).ConfigureAwait(false) is { } details)
                {
                    results.Add(ToCandidate(details) with { Confidence = 1 });
                }
            }

            if (results.Count > 0)
            {
                return results;
            }
        }

        if (clues.SteamAppId is { } appId && query is null && providers.FirstOrDefault(p => p.Id == MetadataProviderId.Steam) is { } steam
            && await TryAsync(async () => await steam.GetDetailsAsync(appId.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false), steam, log)
                .ConfigureAwait(false) is { } byId)
        {
            results.Add(ToCandidate(byId) with { Confidence = 1 });
        }

        var searches = providers.Select(async provider =>
        {
            var found = await TryAsync(async () => await provider.SearchAsync(clues.Title, cancellationToken).ConfigureAwait(false), provider, log).ConfigureAwait(false) ?? [];
            if (found.Count == 0 && clues.AlternateNames.Count > 0)
            {
                found = await TryAsync(async () => await provider.SearchAsync(clues.AlternateNames[0], cancellationToken).ConfigureAwait(false), provider, log).ConfigureAwait(false) ?? [];
            }

            return found;
        });
        foreach (var found in await Task.WhenAll(searches).ConfigureAwait(false))
        {
            results.AddRange(found.Select(c => c with { Confidence = TitleMatcher.Score(clues, c) }));
        }

        return results
            .GroupBy(c => (c.Provider, c.ExternalId))
            .Select(g => g.MaxBy(c => c.Confidence)!)
            .OrderByDescending(c => c.Confidence)
            .ToList();
    }

    /// <summary>Automatic flow: search, pick, apply (docs/modules/06-metadata.md §1).</summary>
    public async Task AutoMatchAsync(Guid gameId, ITaskContext? ctx = null)
    {
        var token = ctx?.CancellationToken ?? CancellationToken.None;
        await _concurrency.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var game = await _library.GetAsync(gameId, token).ConfigureAwait(false);
            if (game is null)
            {
                return;
            }

            ctx?.ReportProgress(null, LocalizableText.Of("Task.Step.Searching"));
            Action<string>? log = ctx is null ? null : ctx.Log;
            var candidates = await SearchAsync(game, log: log, cancellationToken: token).ConfigureAwait(false);
            foreach (var c in candidates.Take(5))
            {
                ctx?.Log($"{c.Provider} {c.ExternalId} {c.Title} → {c.Confidence:0.00}");
            }

            var order = Order(BuildClues(game)).Select(p => p.Id).ToList();

            // Steam games are identified by their app id: no confirmation needed (docs/modules/07-steam.md §3.1).
            var byAppId = game.SteamAppId is { } appId
                ? candidates.FirstOrDefault(c => c.Provider == MetadataProviderId.Steam && c.ExternalId == appId.ToString(CultureInfo.InvariantCulture))
                : null;
            var pick = byAppId ?? (_settings.Current.Metadata.AutoAdopt ? TitleMatcher.PickAutomatic(candidates, order) : null);
            if (byAppId is not null)
            {
                order = [MetadataProviderId.Steam, .. order.Where(p => p != MetadataProviderId.Steam)];
            }

            if (pick is not null)
            {
                ctx?.ReportProgress(null, LocalizableText.Of("Task.Step.Applying"));
                var secondary = order
                    .Where(p => p != pick.Provider)
                    .Select(p => TitleMatcher.PickAutomatic(candidates, [p]))
                    .OfType<MetadataCandidate>()
                    .ToList();
                await ApplyAsync(gameId, pick, secondary, log, token).ConfigureAwait(false);
                return;
            }

            var status = candidates.Any(c => c.Confidence >= TitleMatcher.PendingThreshold) ? MetadataStatus.Pending : MetadataStatus.NotFound;
            await SaveAsync(gameId, g => g.MetadataStatus = status, token).ConfigureAwait(false);
            ctx?.Log($"No automatic match ({status}).");
        }
        finally
        {
            _concurrency.Release();
        }
    }

    /// <summary>Links the game to a candidate (and optional secondary sources) and merges the data.</summary>
    public async Task ApplyAsync(
        Guid gameId,
        MetadataCandidate primary,
        IReadOnlyList<MetadataCandidate>? secondary = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(primary);
        var provider = Provider(primary.Provider) ?? throw new InvalidOperationException($"Unknown provider {primary.Provider}.");
        var details = await provider.GetDetailsAsync(primary.ExternalId, cancellationToken).ConfigureAwait(false)
                      ?? throw new InvalidOperationException($"{primary.Provider} {primary.ExternalId} not found.");

        var extra = new List<MetadataDetails>();
        foreach (var candidate in secondary ?? [])
        {
            if (Provider(candidate.Provider) is { } p
                && await TryAsync(async () => await p.GetDetailsAsync(candidate.ExternalId, cancellationToken).ConfigureAwait(false), p, log).ConfigureAwait(false) is { } d)
            {
                extra.Add(d);
            }
        }

        var now = _time.GetUtcNow();
        foreach (var (d, confidence) in extra.Select(d => (d, secondary!.First(c => c.Provider == d.Provider).Confidence)).Prepend((details, primary.Confidence)))
        {
            await _links.UpsertAsync(new MetadataLink
            {
                GameId = gameId,
                Provider = d.Provider,
                ExternalId = d.ExternalId,
                Confidence = confidence,
                MatchedAt = now,
                LastFetchedAt = now,
                RawSnapshot = d.Raw,
            }, cancellationToken).ConfigureAwait(false);
        }

        await MergeAndSaveAsync(gameId, details, extra, log, cancellationToken).ConfigureAwait(false);
        LogApplied(gameId, primary.Provider, primary.ExternalId);
    }

    /// <summary>Re-fetches all linked sources and merges them again (locked fields stay).</summary>
    public async Task RefreshAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        var links = await _links.GetForGameAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (links.Count == 0)
        {
            var game = await _library.GetAsync(gameId, cancellationToken).ConfigureAwait(false);
            if (game is not null)
            {
                await AutoMatchAsync(gameId).ConfigureAwait(false);
            }

            return;
        }

        var ordered = links.OrderByDescending(l => l.Confidence).ThenBy(l => l.MatchedAt).ToList();
        var primary = ordered[0];
        await ApplyAsync(
            gameId,
            new MetadataCandidate { Provider = primary.Provider, ExternalId = primary.ExternalId, Title = string.Empty, Confidence = primary.Confidence },
            ordered.Skip(1).Select(l => new MetadataCandidate { Provider = l.Provider, ExternalId = l.ExternalId, Title = string.Empty, Confidence = l.Confidence }).ToList(),
            null,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<MetadataLink>> GetLinksAsync(Guid gameId, CancellationToken cancellationToken = default) =>
        _links.GetForGameAsync(gameId, cancellationToken);

    /// <summary>Forgets all matches; fields keep their current values.</summary>
    public async Task UnlinkAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        await _links.DeleteForGameAsync(gameId, cancellationToken).ConfigureAwait(false);
        await SaveAsync(gameId, g => g.MetadataStatus = MetadataStatus.None, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Artwork candidates for the picker: artwork provider first, then linked sources.</summary>
    public async Task<IReadOnlyList<MediaRef>> GetArtworkCandidatesAsync(Game game, MediaKind kind, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var list = new List<MediaRef>();
        var links = await _links.GetForGameAsync(game.Id, cancellationToken).ConfigureAwait(false);
        int? steamAppId = BuildClues(game).SteamAppId;
        foreach (var link in links)
        {
            if (Provider(link.Provider) is { } provider
                && await TryAsync(async () => await provider.GetDetailsAsync(link.ExternalId, cancellationToken).ConfigureAwait(false), provider, null).ConfigureAwait(false) is { } d)
            {
                steamAppId ??= d.SteamAppId;
                if (Pick(d, kind) is { } media)
                {
                    list.Add(media);
                }
            }
        }

        // Linked elsewhere but on Steam: Steam's library artwork is a candidate too.
        if (steamAppId is { } appId && links.All(l => l.Provider != MetadataProviderId.Steam)
            && Provider(MetadataProviderId.Steam) is { IsAvailable: true } steam
            && await TryAsync(async () => await steam.GetDetailsAsync(appId.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false), steam, null)
                .ConfigureAwait(false) is { } fromSteam
            && Pick(fromSteam, kind) is { } steamMedia)
        {
            list.Add(steamMedia);
        }

        // Any screenshot can be chosen as the background; the user sees them before choosing.
        if (kind == MediaKind.Hero)
        {
            list.AddRange(game.Screenshots.Where(s => s.Display is not null));
        }

        if (_artwork?.IsAvailable == true)
        {
            try
            {
                list.InsertRange(0, await _artwork.GetArtworkAsync(kind, steamAppId, game.Title, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                LogProviderFailed(ex, MetadataProviderId.SteamGridDb);
            }
        }

        return list.DistinctBy(m => m.Url).ToList();
    }

    /// <summary>Uses an image (remote or a local file) and locks the field.</summary>
    public async Task SetArtworkAsync(Guid gameId, MediaKind kind, MediaRef media, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(media);
        var stored = await StoreAsync(gameId, kind, media, cancellationToken).ConfigureAwait(false);
        await SaveAsync(gameId, g =>
        {
            SetMedia(g, kind, stored);
            g.Lock(MetadataFields.For(kind));
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Copies a local image (e.g. from Steam's library cache) into the game's media directory
    /// and sets it on <paramref name="game"/> without saving or locking: a later metadata
    /// lookup may replace it with a better one.
    /// </summary>
    public async Task UseLocalArtworkAsync(Game game, MediaKind kind, string path, string source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        SetMedia(game, kind, await StoreAsync(game.Id, kind, new MediaRef { LocalPath = path, Source = source }, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Removes an image and locks the field so refreshes do not bring it back.</summary>
    public Task ClearArtworkAsync(Guid gameId, MediaKind kind, CancellationToken cancellationToken = default) =>
        SaveAsync(gameId, g =>
        {
            SetMedia(g, kind, null);
            g.Lock(MetadataFields.For(kind));
        }, cancellationToken);

    /// <summary>Removes all downloaded images of a game (when it is deleted).</summary>
    public void DeleteMedia(Guid gameId)
    {
        var dir = MediaDirectory(gameId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Applies details to a game, skipping locked fields (docs/modules/06-metadata.md §6).</summary>
    public static void Merge(Game game, MetadataDetails details, IReadOnlyList<MetadataDetails> secondary, TitleLanguage titleLanguage, string language)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(secondary);
        var all = secondary.Prepend(details).ToList();

        if (!game.IsLocked(MetadataFields.Title))
        {
            game.Title = ChooseTitle(all, titleLanguage, language) ?? game.Title;
        }

        var original = details.OriginalTitle ?? secondary.Select(s => s.OriginalTitle).FirstOrDefault(t => t is not null);
        if (!game.IsLocked(MetadataFields.OriginalTitle))
        {
            game.OriginalTitle = original is not null && original != game.Title ? original : null;
        }

        if (!game.IsLocked(MetadataFields.Description))
        {
            // Prefer a description written in the interface language (e.g. Bangumi for Chinese).
            var native = secondary.FirstOrDefault(s => s.Description is not null && WritesIn(s.Provider, language));
            game.Description = (WritesIn(details.Provider, language) ? details.Description : null)
                               ?? native?.Description ?? details.Description ?? secondary.Select(s => s.Description).FirstOrDefault(d => d is not null)
                               ?? game.Description;
        }

        if (!game.IsLocked(MetadataFields.ReleaseDate))
        {
            game.ReleaseDate = all.Select(d => d.ReleaseDate).FirstOrDefault(d => d is not null) ?? game.ReleaseDate;
        }

        if (!game.IsLocked(MetadataFields.Developers) && all.FirstOrDefault(d => d.Developers.Count > 0) is { } dev)
        {
            game.Developers = [.. dev.Developers];
        }

        if (!game.IsLocked(MetadataFields.Publishers) && all.FirstOrDefault(d => d.Publishers.Count > 0) is { } pub)
        {
            game.Publishers = [.. pub.Publishers];
        }

        if (!game.IsLocked(MetadataFields.Tags))
        {
            var tags = all.SelectMany(d => d.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxTags).ToList();
            if (tags.Count > 0)
            {
                game.Tags = tags;
            }
        }

        var screenshots = all.FirstOrDefault(d => d.Screenshots.Count > 0)?.Screenshots;
        if (screenshots is not null)
        {
            game.Screenshots = [.. screenshots.Take(12)];
        }

        game.MetadataStatus = MetadataStatus.Matched;
    }

    private async Task MergeAndSaveAsync(Guid gameId, MetadataDetails details, IReadOnlyList<MetadataDetails> secondary, Action<string>? log, CancellationToken cancellationToken)
    {
        var settings = _settings.Current.Metadata;
        var game = await _library.GetAsync(gameId, cancellationToken).ConfigureAwait(false)
                   ?? throw new InvalidOperationException($"Game {gameId} does not exist.");
        Merge(game, details, secondary, settings.TitleLanguage, InterfaceLanguage);

        var steamAppId = BuildClues(game).SteamAppId ?? details.SteamAppId ?? secondary.Select(s => s.SteamAppId).FirstOrDefault(i => i is not null);
        MetadataDetails? steam = null;
        var steamAsked = false;
        foreach (var kind in Enum.GetValues<MediaKind>())
        {
            if (game.IsLocked(MetadataFields.For(kind)))
            {
                continue;
            }

            var media = await ChooseArtworkAsync(kind, steamAppId, game.Title, details, secondary, log, cancellationToken).ConfigureAwait(false);

            // No source had it, but the game is on Steam (VNDB and Bangumi link to the store):
            // Steam's own library artwork, which needs no key. Asked once, for all kinds.
            if (media is null && steamAppId is { } appId)
            {
                if (!steamAsked)
                {
                    steamAsked = true;
                    steam = await SteamArtworkAsync(appId, game.Title, details, secondary, log, cancellationToken).ConfigureAwait(false);
                }

                media = steam is null ? null : Pick(steam, kind);
            }
            if (media is null)
            {
                continue;
            }

            try
            {
                SetMedia(game, kind, await StoreAsync(gameId, kind, media, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                log?.Invoke($"Could not download {kind}: {ex.Message}");
            }
        }

        await _library.UpdateAsync(game, cancellationToken).ConfigureAwait(false);
    }

    private async Task<MediaRef?> ChooseArtworkAsync(
        MediaKind kind, int? steamAppId, string title, MetadataDetails details, IReadOnlyList<MetadataDetails> secondary,
        Action<string>? log, CancellationToken cancellationToken)
    {
        if (_artwork?.IsAvailable == true)
        {
            try
            {
                var art = await _artwork.GetArtworkAsync(kind, steamAppId, title, cancellationToken).ConfigureAwait(false);
                var nsfwAllowed = _settings.Current.Metadata.Nsfw != NsfwMode.Hide;
                var pick = art.FirstOrDefault(a => nsfwAllowed || !a.IsNsfw);
                if (pick is not null)
                {
                    return pick;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                log?.Invoke($"SteamGridDB: {ex.Message}");
            }
        }

        return Pick(details, kind) ?? secondary.Select(s => Pick(s, kind)).FirstOrDefault(m => m is not null);
    }

    // Steam's library artwork for a game linked to the store by another source; null when Steam
    // is already one of the sources (its artwork was considered) or does not answer.
    private async Task<MetadataDetails?> SteamArtworkAsync(
        int appId, string title, MetadataDetails details, IReadOnlyList<MetadataDetails> secondary, Action<string>? log,
        CancellationToken cancellationToken)
    {
        if (details.Provider == MetadataProviderId.Steam || secondary.Any(s => s.Provider == MetadataProviderId.Steam)
            || Provider(MetadataProviderId.Steam) is not { IsAvailable: true } steam)
        {
            return null;
        }

        var found = await TryAsync(async () => await steam.GetDetailsAsync(appId.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false), steam, log)
            .ConfigureAwait(false);
        LogSteamArtwork(title, appId, found is not null);
        return found;
    }

    private static MediaRef? Pick(MetadataDetails details, MediaKind kind) => kind switch
    {
        MediaKind.Cover => details.Cover,
        MediaKind.Hero => details.Hero,
        _ => details.Logo,
    };

    private static void SetMedia(Game game, MediaKind kind, MediaRef? media)
    {
        switch (kind)
        {
            case MediaKind.Cover:
                game.Cover = media;
                break;
            case MediaKind.Hero:
                game.Hero = media;
                break;
            default:
                game.Logo = media;
                break;
        }
    }

    /// <summary>Downloads (or copies) an image into the game's media directory.</summary>
    private async Task<MediaRef> StoreAsync(Guid gameId, MediaKind kind, MediaRef media, CancellationToken cancellationToken)
    {
        var dir = MediaDirectory(gameId);
        Directory.CreateDirectory(dir);
        var source = media.LocalPath ?? media.Url ?? throw new ArgumentException("The image has no source.", nameof(media));
        var extension = Path.GetExtension(new Uri(source, UriKind.RelativeOrAbsolute) is { IsAbsoluteUri: true } uri && !uri.IsFile
            ? uri.AbsolutePath
            : source).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp"))
        {
            extension = ".jpg";
        }

        // A new file name each time so image caches never show the previous picture.
        var target = Path.Combine(dir, $"{kind.ToString().ToLowerInvariant()}-{_time.GetUtcNow().ToUnixTimeMilliseconds()}{extension}");
        if (media.LocalPath is { } local && File.Exists(local))
        {
            File.Copy(local, target, overwrite: true);
        }
        else
        {
            await _downloader.DownloadAsync(new Uri(source), target, null, cancellationToken).ConfigureAwait(false);
        }

        // Name the file after what it contains: a ".jpg" URL may well serve WebP or PNG.
        if (ImageFormat.ExtensionOf(target) is { } actual && actual != extension &&
            !(actual == ".jpg" && extension == ".jpeg"))
        {
            var renamed = Path.ChangeExtension(target, actual);
            File.Move(target, renamed, overwrite: true);
            LogImageRenamed(target, actual);
            target = renamed;
        }

        foreach (var old in Directory.GetFiles(dir, kind.ToString().ToLowerInvariant() + "-*"))
        {
            if (old != target)
            {
                File.Delete(old);
            }
        }

        return media with { LocalPath = target };
    }

    private async Task SaveAsync(Guid gameId, Action<Game> change, CancellationToken cancellationToken)
    {
        var game = await _library.GetAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return;
        }

        change(game);
        await _library.UpdateAsync(game, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Provider order by clues (docs/modules/06-metadata.md §3).</summary>
    private IEnumerable<IMetadataProvider> Order(MetadataClues clues)
    {
        MetadataProviderId[] order = clues.IsLikelyVisualNovel
            ? [MetadataProviderId.Vndb, MetadataProviderId.Bangumi, MetadataProviderId.Steam]
            : [MetadataProviderId.Steam, MetadataProviderId.Vndb, MetadataProviderId.Bangumi];
        return order.Select(Provider).OfType<IMetadataProvider>();
    }

    private static MetadataCandidate ToCandidate(MetadataDetails d) => new()
    {
        Provider = d.Provider,
        ExternalId = d.ExternalId,
        Title = d.Title,
        OriginalTitle = d.OriginalTitle,
        Titles = [.. d.LocalizedTitles.Values, .. d.Aliases],
        Year = TitleMatcher.ParseYear(d.ReleaseDate),
        Developers = d.Developers,
        ThumbnailUrl = d.Cover?.ThumbnailUrl ?? d.Cover?.Url,
        IsNsfw = d.Cover?.IsNsfw ?? false,
        Url = d.Url,
    };

    private static string? ChooseTitle(List<MetadataDetails> all, TitleLanguage preference, string language)
    {
        var primary = all[0];
        if (preference == TitleLanguage.Original)
        {
            return primary.OriginalTitle ?? primary.Title;
        }

        foreach (var d in all)
        {
            if (Localized(d, language) is { } localized)
            {
                return localized;
            }
        }

        // Steam names are already localized; VNDB's main title is romanized, so prefer the original script.
        return primary.Provider == MetadataProviderId.Steam ? primary.Title : primary.OriginalTitle ?? primary.Title;
    }

    private static string? Localized(MetadataDetails d, string language)
    {
        if (d.LocalizedTitles.TryGetValue(language, out var exact))
        {
            return exact;
        }

        var prefix = language.Split('-')[0];
        return d.LocalizedTitles.FirstOrDefault(kv => kv.Key.Split('-')[0] == prefix).Value;
    }

    private static bool WritesIn(MetadataProviderId provider, string language) => provider switch
    {
        MetadataProviderId.Bangumi => language.StartsWith("zh", StringComparison.Ordinal),
        MetadataProviderId.Steam => true, // requested in the interface language
        _ => language.StartsWith("en", StringComparison.Ordinal),
    };

    private async Task<T?> TryAsync<T>(Func<Task<T?>> call, IMetadataProvider provider, Action<string>? log)
        where T : class
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException
                                       or System.Text.Json.JsonException or FormatException)
        {
            LogProviderFailed(ex, provider.Id);
            log?.Invoke($"{provider.Id}: {ex.Message}");
            return null;
        }
    }

    private static int? ReadSteamAppId(string installDirectory)
    {
        try
        {
            var file = Path.Combine(installDirectory, "steam_appid.txt");
            return File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Artwork {File} is {Format}; stored with that extension")]
    private partial void LogImageRenamed(string file, string format);

    [LoggerMessage(Level = LogLevel.Information, Message = "Artwork for 「{Game}」 missing from its sources; asked Steam (app {AppId}): found {Found}")]
    private partial void LogSteamArtwork(string game, int appId, bool found);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied metadata to {GameId} from {Provider} {ExternalId}")]
    private partial void LogApplied(Guid gameId, MetadataProviderId provider, string externalId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Metadata provider {Provider} failed")]
    private partial void LogProviderFailed(Exception exception, MetadataProviderId provider);
}
