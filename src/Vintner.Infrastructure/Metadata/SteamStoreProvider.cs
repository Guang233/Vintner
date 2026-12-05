using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Vintner.Core.Metadata;

namespace Vintner.Infrastructure.Metadata;

/// <summary>
/// Steam store (undocumented storesearch/appdetails endpoints; docs/modules/06-metadata.md §2.3).
/// Library artwork comes from the Steam CDN by AppID.
/// </summary>
internal sealed partial class SteamStoreProvider(MetadataHttp http, MetadataOptions options) : IMetadataProvider
{
    private const string Cdn = "https://cdn.cloudflare.steamstatic.com/steam/apps/";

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
        return items?.OfType<JsonObject>()
            .Where(i => i["type"]?.GetValue<string>() == "app")
            .Select(i => new MetadataCandidate
            {
                Provider = MetadataProviderId.Steam,
                ExternalId = i["id"]!.ToString(),
                Title = i["name"]?.GetValue<string>() ?? string.Empty,
                ThumbnailUrl = $"{Cdn}{i["id"]}/library_600x900.jpg",
                Url = $"https://store.steampowered.com/app/{i["id"]}",
            })
            .ToList() ?? [];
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
        var cover = await FirstExistingAsync(["library_600x900_2x.jpg", "library_600x900.jpg"], appId, cancellationToken).ConfigureAwait(false);
        var hero = await FirstExistingAsync(["library_hero.jpg"], appId, cancellationToken).ConfigureAwait(false);
        var logo = await FirstExistingAsync(["logo.png"], appId, cancellationToken).ConfigureAwait(false);
        var nsfw = IsAdult(data);
        return details with
        {
            Cover = cover is null ? null : new MediaRef { Url = cover, ThumbnailUrl = $"{Cdn}{appId}/library_600x900.jpg", IsNsfw = nsfw, Source = "Steam" },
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
