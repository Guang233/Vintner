using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Vintner.Core.Metadata;

namespace Vintner.Infrastructure.Metadata;

/// <summary>VNDB HTTP API v2 "Kana". No credentials needed.</summary>
internal sealed partial class VndbProvider(MetadataHttp http) : IMetadataProvider
{
    private const string Endpoint = "https://api.vndb.org/kana/";

    private const string SearchFields =
        "id,title,alttitle,titles.title,titles.lang,aliases,released,developers.name,image.thumbnail,image.sexual";

    private const string DetailFields =
        "id,title,alttitle,titles.title,titles.lang,titles.official,titles.main,aliases,olang,released,developers.name," +
        "image.url,image.thumbnail,image.sexual,description,tags.name,tags.rating,tags.spoiler,tags.lie," +
        "screenshots.url,screenshots.thumbnail,screenshots.sexual,screenshots.violence,screenshots.dims,extlinks.name,extlinks.id";

    private const string ReleaseFields = "released,official,patch,vns.id,vns.rtype,extlinks.name,extlinks.id";

    public MetadataProviderId Id => MetadataProviderId.Vndb;

    public bool IsAvailable => true;

    public async Task<IReadOnlyList<MetadataCandidate>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var results = await QueryAsync("vn", new JsonArray("search", "=", query), SearchFields, 10, TimeSpan.FromDays(1), cancellationToken).ConfigureAwait(false);
        return results.Select(ParseCandidate).ToList();
    }

    public async Task<MetadataDetails?> GetDetailsAsync(string externalId, CancellationToken cancellationToken = default)
    {
        var results = await QueryAsync("vn", new JsonArray("id", "=", externalId), DetailFields, 1, TimeSpan.FromDays(7), cancellationToken).ConfigureAwait(false);
        if (results.Count == 0)
        {
            return null;
        }

        var details = ParseDetails(results[0]);
        return details.SteamAppId is null
            ? details with { SteamAppId = await SteamReleaseAsync(externalId, cancellationToken).ConfigureAwait(false) }
            : details;
    }

    // VNDB links the store at the release sold there (often a translation), rarely at the novel itself.
    private async Task<int?> SteamReleaseAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            var releases = await QueryAsync(
                "release",
                new JsonArray("and", new JsonArray("vn", "=", new JsonArray("id", "=", id)), new JsonArray("extlink", "=", "steam")),
                ReleaseFields, 50, TimeSpan.FromDays(7), cancellationToken).ConfigureAwait(false);
            return PickSteamRelease(id, releases);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Everything else about the novel is known already.
            return null;
        }
    }

    /// <summary>The store page of the complete game: no trials, patches or fan releases, and rather not a bundle.</summary>
    internal static int? PickSteamRelease(string id, IEnumerable<JsonObject> releases) => releases
        .Where(r => r["official"]?.GetValue<bool>() != false && r["patch"]?.GetValue<bool>() != true
            && r["vns"]?.AsArray().OfType<JsonObject>().Any(v => Str(v, "id") == id && Str(v, "rtype") == "complete") == true)
        .OrderBy(r => r["vns"]!.AsArray().Count)
        .ThenBy(r => Str(r, "released"), StringComparer.Ordinal)
        .Select(SteamLink)
        .FirstOrDefault(i => i is not null);

    private static int? SteamLink(JsonObject entry) => entry["extlinks"]?.AsArray().OfType<JsonObject>()
        .Where(l => Str(l, "name") == "steam")
        .Select(l => int.TryParse(l["id"]?.ToString(), CultureInfo.InvariantCulture, out var appId) ? appId : (int?)null)
        .FirstOrDefault(i => i is not null);

    public string? ParseId(string text) =>
        IdPattern().Match(text.Trim()) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;

    private async Task<List<JsonObject>> QueryAsync(string entry, JsonArray filters, string fields, int count, TimeSpan cacheFor, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["filters"] = filters, ["fields"] = fields, ["results"] = count }.ToJsonString();
        var json = await http.SendAsync(new MetadataHttp.Request
        {
            Provider = "vndb",
            Method = HttpMethod.Post,
            Url = new Uri(Endpoint + entry),
            JsonBody = body,
            CacheFor = cacheFor,
        }, cancellationToken).ConfigureAwait(false);
        return json is null ? [] : (JsonNode.Parse(json)?["results"]?.AsArray().OfType<JsonObject>().ToList() ?? []);
    }

    internal static MetadataCandidate ParseCandidate(JsonObject vn) => new()
    {
        Provider = MetadataProviderId.Vndb,
        ExternalId = Str(vn, "id")!,
        Title = Str(vn, "title") ?? string.Empty,
        OriginalTitle = Str(vn, "alttitle"),
        Titles = [.. Titles(vn).Values, .. Strings(vn["aliases"])],
        Year = TitleMatcher.ParseYear(Str(vn, "released")),
        Developers = Names(vn["developers"]),
        ThumbnailUrl = vn["image"]?["thumbnail"]?.GetValue<string>(),
        IsNsfw = IsSexual(vn["image"]),
        Url = "https://vndb.org/" + Str(vn, "id"),
    };

    internal static MetadataDetails ParseDetails(JsonObject vn)
    {
        var id = Str(vn, "id")!;
        var image = vn["image"];
        return new MetadataDetails
        {
            Provider = MetadataProviderId.Vndb,
            ExternalId = id,
            Title = Str(vn, "title") ?? id,
            OriginalTitle = Str(vn, "alttitle"),
            LocalizedTitles = Titles(vn, officialOnly: true),
            Aliases = Strings(vn["aliases"]),
            Description = MetadataText.FromVndb(Str(vn, "description")),
            ReleaseDate = Str(vn, "released") is { } released && released != "TBA" ? released : null,
            Developers = Names(vn["developers"]),
            Tags = vn["tags"]?.AsArray().OfType<JsonObject>()
                .Where(t => t["spoiler"]?.GetValue<int>() == 0 && t["lie"]?.GetValue<bool>() != true && t["rating"]?.GetValue<double>() >= 2)
                .OrderByDescending(t => t["rating"]!.GetValue<double>())
                .Select(t => Str(t, "name")!)
                .ToList() ?? [],
            Cover = image is null ? null : new MediaRef
            {
                Url = image["url"]?.GetValue<string>(),
                ThumbnailUrl = image["thumbnail"]?.GetValue<string>(),
                IsNsfw = IsSexual(image),
                Source = "VNDB",
            },
            Screenshots = vn["screenshots"]?.AsArray().OfType<JsonObject>()
                .Select(s => new MediaRef
                {
                    Url = s["url"]?.GetValue<string>(),
                    ThumbnailUrl = s["thumbnail"]?.GetValue<string>(),
                    IsNsfw = IsSexual(s),
                    IsSafe = IsSafe(s),
                    Width = Dimension(s, 0),
                    Height = Dimension(s, 1),
                    Source = "VNDB",
                })
                .ToList() ?? [],
            SteamAppId = SteamLink(vn),
            Url = "https://vndb.org/" + id,
            Raw = vn.ToJsonString(),
        };
    }

    /// <summary>VNDB's sexual rating is an average between 0 (safe) and 2 (explicit).</summary>
    private static bool IsSexual(JsonNode? image) => image?["sexual"] is { } s && s.GetValue<double>() >= 1;

    // VNDB rates images by votes from 0 (safe) to 2 (explicit or brutal); an average under 0.5
    // is what VNDB itself shows as "safe" and "tame".
    private static bool? IsSafe(JsonNode? image) =>
        image?["sexual"] is { } sexual && image["violence"] is { } violence
            ? sexual.GetValue<double>() < 0.5 && violence.GetValue<double>() < 0.5
            : null;

    private static int? Dimension(JsonNode? image, int index) =>
        image?["dims"] is JsonArray { Count: 2 } dims ? dims[index]?.GetValue<int>() : null;

    private static Dictionary<string, string> Titles(JsonObject vn, bool officialOnly = false)
    {
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var t in vn["titles"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            if (officialOnly && t["official"]?.GetValue<bool>() != true)
            {
                continue;
            }

            if (Str(t, "lang") is { } lang && Str(t, "title") is { } title)
            {
                titles[lang] = title;
            }
        }

        return titles;
    }

    private static string? Str(JsonNode node, string name) =>
        node[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static List<string> Strings(JsonNode? array) =>
        array?.AsArray().Select(n => n?.GetValue<string>()).OfType<string>().ToList() ?? [];

    private static List<string> Names(JsonNode? array) =>
        array?.AsArray().OfType<JsonObject>().Select(o => Str(o, "name")).OfType<string>().ToList() ?? [];

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?(?:vndb\.org/)?(v\d+)(?:[/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();
}
