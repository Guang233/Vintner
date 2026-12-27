using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Vintner.Core.Metadata;

namespace Vintner.Infrastructure.Metadata;

/// <summary>
/// Steam store (undocumented storesearch/appdetails endpoints).
/// Library artwork: the store tells the addresses, which contain a hash for newer games;
/// the addresses made from the AppID alone only work for older ones.
/// </summary>
internal sealed partial class SteamStoreProvider(MetadataHttp http, MetadataOptions options, ICredentialStore credentials) : IMetadataProvider
{
    private const string Cdn = "https://cdn.cloudflare.steamstatic.com/steam/apps/";
    private const string AssetCdn = "https://shared.cloudflare.steamstatic.com/store_item_assets/";

    /// <summary>Addresses of a game's library artwork; null where the store names none.</summary>
    internal sealed record LibraryAssets(string? Cover, string? CoverThumbnail, string? Hero);

    public MetadataProviderId Id => MetadataProviderId.Steam;

    public bool IsAvailable => true;

    private string SteamLanguage => options.Language switch
    {
        "zh-Hans" => "schinese",
        "zh-Hant" => "tchinese",
        "ja" => "japanese",
        "ko" => "koreana",
        _ => "english",
    };

    public async Task<IReadOnlyList<MetadataCandidate>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var json = await http.SendAsync(new MetadataHttp.Request
        {
            Provider = "steam",
            Url = new Uri($"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(query)}&l={SteamLanguage}&cc=US"),
            MinInterval = TimeSpan.FromMilliseconds(500),
        }, cancellationToken).ConfigureAwait(false);
        var items = json is null ? null : JsonNode.Parse(json)?["items"]?.AsArray();
        var apps = items?.OfType<JsonObject>()
            .Where(i => i["type"]?.GetValue<string>() == "app")
            .Select(i => (Id: i["id"]!.GetValue<int>(), Name: i["name"]?.GetValue<string>() ?? string.Empty))
            .ToList() ?? [];
        var assets = await GetAssetsAsync(apps.Select(a => a.Id).ToList(), cancellationToken).ConfigureAwait(false);
        return apps
            .Select(a => new MetadataCandidate
            {
                Provider = MetadataProviderId.Steam,
                ExternalId = a.Id.ToString(CultureInfo.InvariantCulture),
                Title = a.Name,
                ThumbnailUrl = assets.GetValueOrDefault(a.Id)?.CoverThumbnail ?? $"{Cdn}{a.Id}/library_600x900.jpg",
                Url = $"https://store.steampowered.com/app/{a.Id}",
            })
            .ToList();
    }

    public async Task<MetadataDetails?> GetDetailsAsync(string externalId, CancellationToken cancellationToken = default)
    {
        if (!int.TryParse(externalId, CultureInfo.InvariantCulture, out var appId))
        {
            return null;
        }

        var json = await http.SendAsync(new MetadataHttp.Request
        {
            Provider = "steam",
            Url = new Uri($"https://store.steampowered.com/api/appdetails?appids={appId}&l={SteamLanguage}"),
            CacheFor = TimeSpan.FromDays(7),
            MinInterval = TimeSpan.FromMilliseconds(500),
        }, cancellationToken).ConfigureAwait(false);
        var entry = json is null ? null : JsonNode.Parse(json)?[appId.ToString(CultureInfo.InvariantCulture)];
        if (entry?["success"]?.GetValue<bool>() != true || entry["data"] is not JsonObject data)
        {
            return null;
        }

        var details = ParseDetails(appId, data);
        var assets = (await GetAssetsAsync([appId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(appId);
        var cover = assets?.Cover
            ?? await FirstExistingAsync(["library_600x900_2x.jpg", "library_600x900.jpg"], appId, cancellationToken).ConfigureAwait(false);
        var hero = assets?.Hero ?? await FirstExistingAsync(["library_hero.jpg"], appId, cancellationToken).ConfigureAwait(false);
        var logo = await LogoFromSteamCmdAsync(appId, cancellationToken).ConfigureAwait(false)
            ?? await LogoFromSteamGridDbAsync(appId, cancellationToken).ConfigureAwait(false)
            ?? await FirstExistingAsync(["logo.png"], appId, cancellationToken).ConfigureAwait(false);
        var nsfw = IsAdult(data);
        return details with
        {
            Cover = cover is null ? null : new MediaRef { Url = cover, ThumbnailUrl = assets?.CoverThumbnail ?? $"{Cdn}{appId}/library_600x900.jpg", IsNsfw = nsfw, Source = "Steam" },
            Hero = hero is null ? details.Hero : new MediaRef { Url = hero, IsNsfw = nsfw, Source = "Steam" },
            Logo = logo is null ? null : new MediaRef { Url = logo, IsNsfw = nsfw, Source = "Steam" },
        };
    }

    public string? ParseId(string text) =>
        IdPattern().Match(text.Trim()) is { Success: true } m ? m.Groups[1].Value : null;

    internal static MetadataDetails ParseDetails(int appId, JsonObject data)
    {
        var nsfw = IsAdult(data);
        var dateText = data["release_date"]?["date"]?.GetValue<string>();
        var background = data["background_raw"]?.GetValue<string>();
        return new MetadataDetails
        {
            Provider = MetadataProviderId.Steam,
            ExternalId = appId.ToString(CultureInfo.InvariantCulture),
            Title = data["name"]?.GetValue<string>() ?? appId.ToString(CultureInfo.InvariantCulture),
            Description = MetadataText.FromHtml(data["about_the_game"]?.GetValue<string>()) ?? MetadataText.Tidy(data["short_description"]?.GetValue<string>()),
            ReleaseDate = ParseDate(dateText),
            Developers = Strings(data["developers"]),
            Publishers = Strings(data["publishers"]),
            Tags = data["genres"]?.AsArray().OfType<JsonObject>().Select(g => g["description"]?.GetValue<string>()).OfType<string>().ToList() ?? [],
            Hero = background is null ? null : new MediaRef { Url = background, IsNsfw = nsfw, Source = "Steam" },
            Screenshots = data["screenshots"]?.AsArray().OfType<JsonObject>()
                .Select(s => new MediaRef
                {
                    Url = s["path_full"]?.GetValue<string>(),
                    ThumbnailUrl = s["path_thumbnail"]?.GetValue<string>(),
                    IsNsfw = nsfw,
                    Source = "Steam",
                })
                .ToList() ?? [],
            SteamAppId = appId,
            Url = $"https://store.steampowered.com/app/{appId}",
            Raw = data.ToJsonString(),
        };
    }

    /// <summary>Content descriptors 3 (adult-only sexual content) and 4 (frequent nudity or sexual content).</summary>
    internal static bool IsAdult(JsonObject data) =>
        data["content_descriptors"]?["ids"]?.AsArray().Any(i => i?.GetValue<int>() is 3 or 4) == true;

    /// <summary>English dates are parsed fully; localized ones give the year.</summary>
    internal static string? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string[] formats = ["d MMM, yyyy", "MMM d, yyyy", "d MMM yyyy", "MMM yyyy"];
        if (DateTime.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return text.Contains(',', StringComparison.Ordinal) || char.IsDigit(text[0])
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : date.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }

        return TitleMatcher.ParseYear(text)?.ToString(CultureInfo.InvariantCulture);
    }

    // The store does not tell the logo's address. Steam's app information does; it is not on the web,
    // but steamcmd.net (a community service, no key) passes it on.
    private Task<string?> LogoFromSteamCmdAsync(int appId, CancellationToken cancellationToken) =>
        AskForLogoAsync(appId, new MetadataHttp.Request
        {
            Provider = "steamcmd",
            Url = new Uri($"https://api.steamcmd.net/v1/info/{appId}"),
            CacheFor = TimeSpan.FromDays(7),
        }, cancellationToken);

    // SteamGridDB keeps a copy of the same information, apart from the pictures its users make. It needs
    // the user's key and may be out of date, so it comes second and the picture has to be there.
    internal async Task<string?> LogoFromSteamGridDbAsync(int appId, CancellationToken cancellationToken)
    {
        if (credentials.GetValue(CredentialNames.SteamGridDbKey) is not { Length: > 0 } key)
        {
            return null;
        }

        var logo = await AskForLogoAsync(appId, new MetadataHttp.Request
        {
            Provider = "steamgriddb",
            Url = new Uri($"https://www.steamgriddb.com/api/v2/games/steam/{appId}?platformdata=steam"),
            BearerToken = key,
            CacheFor = TimeSpan.FromDays(7),
        }, cancellationToken).ConfigureAwait(false);
        return logo is not null && await http.ExistsAsync(new Uri(logo), cancellationToken).ConfigureAwait(false) ? logo : null;
    }

    private async Task<string?> AskForLogoAsync(int appId, MetadataHttp.Request request, CancellationToken cancellationToken)
    {
        // The logo is an extra: a slow service must not hold up everything else.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var json = await http.SendAsync(request, limit.Token).ConfigureAwait(false);
            return json is null ? null : ParseLogo(appId, json, SteamLanguage);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
                                       || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>The logo in the given language, else in English, else in any; the large one if there is one.</summary>
    internal static string? ParseLogo(int appId, string json, string language)
    {
        var id = appId.ToString(CultureInfo.InvariantCulture);
        var data = JsonNode.Parse(json)?["data"];
        var fromSteamCmd = data?[id]?["common"]?["library_assets_full"]?["library_logo"];
        var fromSteamGridDb = (data?["external_platform_data"]?["steam"] as JsonArray)?
            .FirstOrDefault(g => g?["id"]?.ToString() == id)?["metadata"]?["library_logo_full"];
        if ((fromSteamCmd ?? fromSteamGridDb) is not JsonObject logo)
        {
            return null;
        }

        var large = logo["image2x"] as JsonObject;
        var small = logo["image"] as JsonObject;
        var languages = new[] { language, "english" }
            .Concat((small ?? []).Select(l => l.Key))
            .Concat((large ?? []).Select(l => l.Key));
        var file = languages
            .Select(l => large?[l]?.GetValue<string>() ?? small?[l]?.GetValue<string>())
            .FirstOrDefault(f => !string.IsNullOrEmpty(f));
        return file is null ? null : $"{AssetCdn}steam/apps/{id}/{file}";
    }

    private async Task<Dictionary<int, LibraryAssets>> GetAssetsAsync(List<int> appIds, CancellationToken cancellationToken)
    {
        if (appIds.Count == 0)
        {
            return [];
        }

        var input = new JsonObject
        {
            ["ids"] = new JsonArray([.. appIds.Select(id => (JsonNode)new JsonObject { ["appid"] = id })]),
            ["context"] = new JsonObject { ["language"] = SteamLanguage, ["country_code"] = "US" },
            ["data_request"] = new JsonObject { ["include_assets"] = true },
        };
        try
        {
            var json = await http.SendAsync(new MetadataHttp.Request
            {
                Provider = "steam",
                Url = new Uri($"https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(input.ToJsonString())}"),
                MinInterval = TimeSpan.FromMilliseconds(500),
            }, cancellationToken).ConfigureAwait(false);
            return json is null ? [] : ParseAssets(json);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
                                       || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The names and descriptions are still worth having; older games have the fixed addresses.
            return [];
        }
    }

    internal static Dictionary<int, LibraryAssets> ParseAssets(string json)
    {
        var result = new Dictionary<int, LibraryAssets>();
        foreach (var item in JsonNode.Parse(json)?["response"]?["store_items"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            if (item["appid"]?.GetValue<int>() is not (> 0 and var appId) || item["assets"] is not JsonObject assets
                || assets["asset_url_format"]?.GetValue<string>() is not { Length: > 0 } format)
            {
                continue;
            }

            string? Address(string name) => assets[name]?.GetValue<string>() is { Length: > 0 } file
                ? AssetCdn + format.Replace("${FILENAME}", file, StringComparison.Ordinal)
                : null;
            var small = Address("library_capsule");
            var large = Address("library_capsule_2x");
            result[appId] = new LibraryAssets(large ?? small, small ?? large, Address("library_hero"));
        }

        return result;
    }

    private async Task<string?> FirstExistingAsync(string[] names, int appId, CancellationToken cancellationToken)
    {
        foreach (var name in names)
        {
            var url = $"{Cdn}{appId}/{name}";
            if (await http.ExistsAsync(new Uri(url), cancellationToken).ConfigureAwait(false))
            {
                return url;
            }
        }

        return null;
    }

    private static List<string> Strings(JsonNode? array) =>
        array?.AsArray().Select(n => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null).OfType<string>().ToList() ?? [];

    [GeneratedRegex(@"^(?:https?://)?store\.steampowered\.com/app/(\d+)|^steam:(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();
}
