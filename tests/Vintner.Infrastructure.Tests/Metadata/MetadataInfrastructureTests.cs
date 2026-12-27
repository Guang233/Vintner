using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Security;
using Vintner.Infrastructure.Metadata;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Tests.Metadata;

/// <summary>Contract tests with hand-written responses shaped like the real APIs.</summary>
public class ProviderParsingTests
{
    [Fact]
    public void Vndb_details()
    {
        var vn = (JsonObject)JsonNode.Parse("""
            {
              "id": "v9999", "title": "Example no Uta", "alttitle": "エグザンプルの詩",
              "titles": [
                { "lang": "ja", "title": "エグザンプルの詩", "official": true, "main": true },
                { "lang": "zh-Hans", "title": "示例之诗", "official": true, "main": false },
                { "lang": "ru", "title": "Пример", "official": false, "main": false }
              ],
              "aliases": ["Exa"], "released": "2015-10-23", "developers": [{ "id": "p1", "name": "Studio" }],
              "image": { "url": "https://t.vndb.org/cv/1.jpg", "thumbnail": "https://t.vndb.org/cv.t/1.jpg", "sexual": 1.2 },
              "description": "Intro [url=/p1]Studio[/url].\n[spoiler]Hidden[/spoiler]",
              "tags": [
                { "name": "Drama", "rating": 2.8, "spoiler": 0, "lie": false },
                { "name": "Twist", "rating": 2.9, "spoiler": 2, "lie": false },
                { "name": "Weak", "rating": 1.1, "spoiler": 0, "lie": false }
              ],
              "screenshots": [
                { "url": "https://t.vndb.org/sf/1.jpg", "thumbnail": "https://t.vndb.org/sf.t/1.jpg", "sexual": 0, "violence": 0.2, "dims": [1280, 720] },
                { "url": "https://t.vndb.org/sf/2.jpg", "thumbnail": "https://t.vndb.org/sf.t/2.jpg", "sexual": 0.6, "violence": 0, "dims": [800, 600] }
              ],
              "extlinks": [{ "name": "steam", "id": 123456, "url": "https://store.steampowered.com/app/123456" }]
            }
            """)!;

        var d = VndbProvider.ParseDetails(vn);

        Assert.Equal("エグザンプルの詩", d.OriginalTitle);
        Assert.Equal(new Dictionary<string, string> { ["ja"] = "エグザンプルの詩", ["zh-Hans"] = "示例之诗" }, d.LocalizedTitles);
        Assert.Equal("Intro Studio.", d.Description);
        Assert.Equal(["Drama"], d.Tags);
        Assert.True(d.Cover!.IsNsfw);
        Assert.False(d.Screenshots[0].IsNsfw);
        Assert.Equal((true, 1280, 720), (d.Screenshots[0].IsSafe!.Value, d.Screenshots[0].Width!.Value, d.Screenshots[0].Height!.Value));

        // Suggestive (but not counted as NSFW): not safe enough to stand in for a background.
        Assert.False(d.Screenshots[1].IsNsfw);
        Assert.False(d.Screenshots[1].IsSafe);
        Assert.Equal(123456, d.SteamAppId);
        Assert.Equal("v17", new VndbProvider(null!).ParseId("https://vndb.org/v17/chars"));
        Assert.Null(new VndbProvider(null!).ParseId("not an id"));
    }

    [Fact]
    public void Vndb_steam_page_is_that_of_the_complete_game()
    {
        static JsonObject Release(string steam, string released, string type = "complete", bool official = true, bool patch = false, bool bundle = false) =>
            (JsonObject)JsonNode.Parse($$"""
                { "released": "{{released}}", "official": {{(official ? "true" : "false")}}, "patch": {{(patch ? "true" : "false")}},
                  "vns": [{ "id": "v1", "rtype": "{{type}}" }{{(bundle ? """, { "id": "v2", "rtype": "complete" }""" : "")}}],
                  "extlinks": [{ "name": "steamdb", "id": "7" }, { "name": "steam", "id": "{{steam}}" }] }
                """)!;

        Assert.Equal(40, VndbProvider.PickSteamRelease("v1",
        [
            Release("10", "2014-01-01", type: "trial"),
            Release("20", "2014-01-02", official: false),
            Release("25", "2014-01-02", patch: true),
            Release("30", "2014-01-03", bundle: true),
            Release("50", "2020-01-01"),
            Release("40", "2015-01-01"),
        ]));
        Assert.Null(VndbProvider.PickSteamRelease("v1", [Release("10", "2014-01-01", type: "trial")]));
    }

    [Fact]
    public void Bangumi_details_and_infobox()
    {
        var subject = (JsonObject)JsonNode.Parse("""
            {
              "id": 4242, "name": "エグザンプル", "name_cn": "示例", "summary": "简介\r\n第二行", "date": "2017-07-28", "nsfw": true,
              "images": { "large": "https://lain.bgm.tv/pic/cover/l/x.jpg", "common": "https://lain.bgm.tv/r/400/pic/cover/l/x.jpg" },
              "tags": [{ "name": "Galgame", "count": 188 }, { "name": "2017", "count": 26 }, { "name": "ADV", "count": 32 }],
              "infobox": [
                { "key": "别名", "value": [{ "v": "Example" }, { "v": "例" }] },
                { "key": "开发", "value": "Studio A、Studio B" },
                { "key": "发行", "value": "Publisher" }
              ]
            }
            """)!;

        var d = BangumiProvider.ParseDetails(subject);

        Assert.Equal("示例", d.Title);
        Assert.Equal("エグザンプル", d.OriginalTitle);
        Assert.Equal("简介\n第二行", d.Description);
        Assert.Equal(["Galgame", "ADV"], d.Tags);
        Assert.Equal(["Example", "例"], d.Aliases);
        Assert.Equal(["Studio A", "Studio B"], d.Developers);
        Assert.Equal(["Publisher"], d.Publishers);
        Assert.True(d.Cover!.IsNsfw);
        Assert.Equal("4242", new BangumiProvider(null!, null!).ParseId("https://bgm.tv/subject/4242"));
    }

    [Fact]
    public void Steam_details_and_dates()
    {
        var data = (JsonObject)JsonNode.Parse("""
            {
              "name": "Example", "developers": ["Dev"], "publishers": ["Pub"],
              "release_date": { "coming_soon": false, "date": "24 Feb, 2017" },
              "about_the_game": "<p>Fun &amp; games</p>", "short_description": "short",
              "genres": [{ "id": "1", "description": "Action" }],
              "background_raw": "https://example.invalid/bg.jpg",
              "screenshots": [{ "path_thumbnail": "https://example.invalid/t.jpg", "path_full": "https://example.invalid/f.jpg" }],
              "content_descriptors": { "ids": [3], "notes": null }
            }
            """)!;

        var d = SteamStoreProvider.ParseDetails(367520, data);

        Assert.Equal("Fun & games", d.Description);
        Assert.Equal("2017-02-24", d.ReleaseDate);
        Assert.Equal(["Action"], d.Tags);
        Assert.True(d.Hero!.IsNsfw);
        Assert.Equal(367520, d.SteamAppId);
        Assert.Equal("2017-02-24", SteamStoreProvider.ParseDate("Feb 24, 2017"));
        Assert.Equal("2017", SteamStoreProvider.ParseDate("2017 年 2 月 24 日"));
        Assert.Equal("1234", new SteamStoreProvider(null!, new MetadataOptions(), null!).ParseId("https://store.steampowered.com/app/1234/Some_Game/"));
    }
}

public sealed class CredentialStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task File_store_round_trips_with_user_only_permissions()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new FileCredentialStore(_temp.Paths);
        await store.SetAsync(CredentialNames.SteamGridDbKey, "secret", ct);
        await store.SetAsync(CredentialNames.BangumiToken, "token", ct);
        await store.SetAsync(CredentialNames.BangumiToken, null, ct);

        var reloaded = new FileCredentialStore(_temp.Paths);
        await reloaded.LoadAsync(ct);

        Assert.Equal("secret", reloaded.GetValue(CredentialNames.SteamGridDbKey));
        Assert.Null(reloaded.GetValue(CredentialNames.BangumiToken));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(reloaded.FilePath));
        }
    }
}

public sealed class SteamAssetsTests
{
    [Fact]
    public void Addresses_of_newer_games_contain_a_hash_and_the_language()
    {
        var assets = SteamStoreProvider.ParseAssets("""
            { "response": { "store_items": [
              { "appid": 3771230, "assets": {
                "asset_url_format": "steam/apps/3771230/${FILENAME}?t=1775182545",
                "library_capsule": "c833/library_600x900_schinese.jpg",
                "library_capsule_2x": "c833/library_600x900_schinese_2x.jpg",
                "library_hero": "48ed/library_hero_schinese.jpg" } },
              { "appid": 10, "assets": { "asset_url_format": "steam/apps/10/${FILENAME}?t=1", "library_capsule": "library_600x900.jpg" } },
              { "id": 999, "success": 15, "visible": false }
            ] } }
            """);

        const string Root = "https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/";
        Assert.Equal([10, 3771230], assets.Keys.Order());
        Assert.Equal(Root + "3771230/c833/library_600x900_schinese_2x.jpg?t=1775182545", assets[3771230].Cover);
        Assert.Equal(Root + "3771230/c833/library_600x900_schinese.jpg?t=1775182545", assets[3771230].CoverThumbnail);
        Assert.Equal(Root + "3771230/48ed/library_hero_schinese.jpg?t=1775182545", assets[3771230].Hero);
        Assert.Equal(Root + "10/library_600x900.jpg?t=1", assets[10].Cover);
        Assert.Null(assets[10].Hero);
    }

    [Theory]
    [InlineData("schinese", "b/logo_schinese_2x.png")]
    [InlineData("japanese", "c/logo_japanese.png")]
    [InlineData("koreana", "a/logo_2x.png")]
    public void Logo_is_in_the_language_of_the_interface_or_in_English(string language, string expected)
    {
        const string Json = """
            { "data": { "20": { "common": { "library_assets_full": { "library_logo": {
              "image": { "english": "a/logo.png", "schinese": "b/logo_schinese.png", "japanese": "c/logo_japanese.png" },
              "image2x": { "english": "a/logo_2x.png", "schinese": "b/logo_schinese_2x.png" } } } } } } }
            """;

        Assert.Equal(
            "https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/20/" + expected,
            SteamStoreProvider.ParseLogo(20, Json, language));
        Assert.Null(SteamStoreProvider.ParseLogo(21, Json, language));
        Assert.Null(SteamStoreProvider.ParseLogo(20, """{ "data": { "20": { "common": {} } } }""", language));
    }

    [Fact]
    public void SteamGridDB_tells_Steams_own_logo_too()
    {
        const string Json = """
            { "success": true, "data": { "id": 5493648, "external_platform_data": { "steam": [
              { "id": "19", "metadata": { "library_logo_full": { "image": { "english": "wrong/logo.png" } } } },
              { "id": "20", "metadata": { "library_logo_full": {
                "image": { "english": "a/logo.png", "schinese": "a/logo_schinese.png" },
                "image2x": { "english": "a/logo_2x.png", "schinese": "a/logo_schinese_2x.png" } } } } ] } } }
            """;

        Assert.EndsWith("/steam/apps/20/a/logo_schinese_2x.png", SteamStoreProvider.ParseLogo(20, Json, "schinese"), StringComparison.Ordinal);
        Assert.Null(SteamStoreProvider.ParseLogo(20, """{ "success": true, "data": { "id": 1 } }""", "schinese"));
    }
}

public sealed class MetadataServiceTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private readonly FakeProvider _provider = new();
    private readonly FakeDownloader _downloader = new();
    private readonly FakeSteam _steam = new();
    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MetadataService Metadata => _services.GetRequiredService<MetadataService>();

    private LibraryService Library => _services.GetRequiredService<LibraryService>();

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.RemoveAll<IMetadataProvider>();
        services.RemoveAll<IArtworkProvider>();
        services.AddSingleton<IMetadataProvider>(_provider);
        services.AddSingleton<IMetadataProvider>(_steam);
        services.AddSingleton<IFileDownloader>(_downloader);
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private Task<Game> AddAsync(string title) => Library.AddAsync(new AddGameRequest
    {
        Title = title,
        Kind = GameKind.Native,
        InstallDirectory = Path.Combine(_temp.Path, "games", title),
        MainExecutable = Path.Combine(_temp.Path, "games", title, "run.sh"),
    }, Ct);

    [Fact]
    public async Task Auto_match_applies_details_downloads_cover_and_keeps_user_edits_on_refresh()
    {
        var game = await AddAsync("example_game");

        await Metadata.AutoMatchAsync(game.Id);

        var matched = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Equal("Example Game", matched.Title);
        Assert.Equal(MetadataStatus.Matched, matched.MetadataStatus);
        Assert.Equal(["Studio"], matched.Developers);
        Assert.True(File.Exists(matched.Cover!.LocalPath));
        Assert.StartsWith(Metadata.MediaDirectory(game.Id), matched.Cover.LocalPath, StringComparison.Ordinal);
        Assert.Equal("fake-1", Assert.Single(await Metadata.GetLinksAsync(game.Id, Ct)).ExternalId);

        // The user renames the game; a refresh must not undo that.
        matched.Title = "My Name";
        matched.Lock(MetadataFields.Title);
        await Library.UpdateAsync(matched, Ct);
        _provider.Description = "Updated";
        await Metadata.RefreshAsync(game.Id, Ct);

        var refreshed = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Equal("My Name", refreshed.Title);
        Assert.Equal("Updated", refreshed.Description);
        Assert.Single(Directory.GetFiles(Metadata.MediaDirectory(game.Id), "cover-*"));
    }

    [Fact]
    public async Task Ambiguous_results_are_left_for_the_user()
    {
        var game = await AddAsync("Example");
        _provider.Ambiguous = true;

        await Metadata.AutoMatchAsync(game.Id);

        Assert.Equal(MetadataStatus.Pending, (await Library.GetAsync(game.Id, Ct))!.MetadataStatus);
        Assert.Empty(await Metadata.GetLinksAsync(game.Id, Ct));
    }

    [Fact]
    public async Task Artwork_from_file_is_copied_and_locked()
    {
        var game = await AddAsync("Example Game");
        var file = Path.Combine(_temp.Path, "mine.png");
        await File.WriteAllBytesAsync(file, [1, 2, 3], Ct);

        await Metadata.SetArtworkAsync(game.Id, MediaKind.Cover, new MediaRef { LocalPath = file, Source = "User" }, Ct);
        await Metadata.AutoMatchAsync(game.Id);

        var updated = (await Library.GetAsync(game.Id, Ct))!;
        Assert.True(updated.IsLocked(MetadataFields.Cover));
        Assert.EndsWith(".png", updated.Cover!.LocalPath, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(updated.Cover.LocalPath!, Ct));
    }

    [Fact]
    public async Task Background_comes_from_Steam_when_the_game_is_on_Steam()
    {
        _provider.SteamAppId = 123456;
        var game = await AddAsync("Example Game");

        await Metadata.AutoMatchAsync(game.Id);

        var matched = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Equal("Steam", matched.Hero!.Source);
        Assert.Equal("Steam", matched.Logo!.Source);
        Assert.True(File.Exists(matched.Hero.LocalPath));

        // Its cover is made for a library, unlike VNDB's picture of the box. Steam is not linked.
        Assert.Equal("Steam", matched.Cover!.Source);
        Assert.Equal(MetadataProviderId.Vndb, Assert.Single(await Metadata.GetLinksAsync(game.Id, Ct)).Provider);
        Assert.Equal(["123456"], _steam.Asked.Distinct());

        // In the picker, Steam's background and the screenshots are offered.
        var candidates = await Metadata.GetArtworkCandidatesAsync(matched, MediaKind.Hero, Ct);
        Assert.Equal(["https://example.invalid/steam-hero.jpg", "https://example.invalid/shot-1.jpg"], candidates.Select(c => c.Url));
    }

    [Fact]
    public async Task Games_not_on_Steam_do_not_ask_Steam()
    {
        var game = await AddAsync("Example Game");

        await Metadata.AutoMatchAsync(game.Id);

        var matched = (await Library.GetAsync(game.Id, Ct))!;
        Assert.Null(matched.Hero);
        Assert.Equal("Fake", matched.Cover!.Source);
        Assert.Empty(_steam.Asked);
    }

    private sealed class FakeSteam : IMetadataProvider
    {
        public List<string> Asked { get; } = [];

        public MetadataProviderId Id => MetadataProviderId.Steam;

        public bool IsAvailable => true;

        public Task<IReadOnlyList<MetadataCandidate>> SearchAsync(string query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MetadataCandidate>>([]);

        public Task<MetadataDetails?> GetDetailsAsync(string externalId, CancellationToken cancellationToken = default)
        {
            Asked.Add(externalId);
            return Task.FromResult<MetadataDetails?>(new MetadataDetails
            {
                Provider = Id,
                ExternalId = externalId,
                Title = "Example Game",
                Cover = new MediaRef { Url = "https://example.invalid/steam-cover.jpg", Source = "Steam" },
                Hero = new MediaRef { Url = "https://example.invalid/steam-hero.jpg", Source = "Steam" },
                Logo = new MediaRef { Url = "https://example.invalid/steam-logo.png", Source = "Steam" },
            });
        }

        public string? ParseId(string text) => null;
    }

    private sealed class FakeProvider : IMetadataProvider
    {
        public bool Ambiguous { get; set; }

        public int? SteamAppId { get; set; }

        public string Description { get; set; } = "Original";

        public MetadataProviderId Id => MetadataProviderId.Vndb;

        public bool IsAvailable => true;

        public Task<IReadOnlyList<MetadataCandidate>> SearchAsync(string query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MetadataCandidate>>(Ambiguous
                ? [new() { Provider = Id, ExternalId = "fake-1", Title = "Example Game" }, new() { Provider = Id, ExternalId = "fake-2", Title = "Example Games" }]
                : [new() { Provider = Id, ExternalId = "fake-1", Title = "Example Game" }]);

        public Task<MetadataDetails?> GetDetailsAsync(string externalId, CancellationToken cancellationToken = default) =>
            Task.FromResult<MetadataDetails?>(new MetadataDetails
            {
                Provider = Id,
                ExternalId = externalId,
                Title = "Example Game",
                LocalizedTitles = new Dictionary<string, string> { ["en"] = "Example Game" },
                Description = Description,
                Developers = ["Studio"],
                Cover = new MediaRef { Url = "https://example.invalid/cover.jpg", Source = "Fake" },
                Screenshots = [new MediaRef { Url = "https://example.invalid/shot-1.jpg", IsSafe = true, Width = 1280, Height = 720, Source = "Fake" }],
                SteamAppId = SteamAppId,
            });

        public string? ParseId(string text) => null;
    }

    private sealed class FakeDownloader : IFileDownloader
    {
        public Task DownloadAsync(Uri url, string destination, IProgress<(long Received, long? Total)>? progress, CancellationToken cancellationToken = default) =>
            File.WriteAllBytesAsync(destination, [0xFF, 0xD8], cancellationToken);

        public Task<string> GetStringAsync(Uri url, CancellationToken cancellationToken = default) => Task.FromResult(string.Empty);
    }
}

public sealed class MetadataMigrationTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Games_from_before_metadata_are_readable_after_upgrade()
    {
        var ct = TestContext.Current.CancellationToken;
        _temp.Paths.EnsureCreated();
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<VintnerDbContext>()
            .UseSqlite($"Data Source={_temp.Paths.DatabasePath}").Options;
        await using (var db = new VintnerDbContext(options))
        {
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(db);
            var previous = db.Database.GetMigrations().Last(m => m.EndsWith("_AddPrefixes", StringComparison.Ordinal));
            await migrator.MigrateAsync(previous, ct);
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Games (Id, Kind, Title, InstallDirectory, Status, IsFavorite, IsHidden, AddedAt, PlaytimeSeconds, Settings) " +
                "VALUES ('6f1c1f8e-0000-0000-0000-000000000001', 'Native', 'Old', '/games/old', 'NotStarted', 0, 0, 0, 0, '{{}}')",
                ct);
            await db.Database.MigrateAsync(ct);
        }

        await using (var db = new VintnerDbContext(options))
        {
            var game = await db.Games.SingleAsync(ct);
            Assert.Equal("Old", game.Title);
            Assert.Empty(game.Tags);
            Assert.Empty(game.LockedFields);
            Assert.Equal(MetadataStatus.None, game.MetadataStatus);
            Assert.Null(game.Cover);
            Assert.True(game.IsInstalled);
            Assert.Equal(PlaytimeMode.Inherit, game.PlaytimeMode);
            Assert.Null(game.SteamAppId);
        }
    }
}
