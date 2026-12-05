using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Vintner.Core.Metadata;

namespace Vintner.Infrastructure.Metadata;

/// <summary>
/// Bangumi (bgm.tv) API v0 (docs/modules/06-metadata.md §2.2). The optional access token
/// (entered by the user) is needed to find adult titles.
/// </summary>
internal sealed partial class BangumiProvider(MetadataHttp http, ICredentialStore credentials) : IMetadataProvider
{
    private const int GameType = 4;

    public MetadataProviderId Id => MetadataProviderId.Bangumi;

    public bool IsAvailable => true;

    private string? Token => credentials.GetValue(CredentialNames.BangumiToken);

    public async Task<IReadOnlyList<MetadataCandidate>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var body = new JsonObject
        {
            ["keyword"] = query,
            ["filter"] = new JsonObject { ["type"] = new JsonArray(GameType) },
        }.ToJsonString();
        var json = await http.SendAsync(new MetadataHttp.Request
        {
            Provider = "bangumi",
            Method = HttpMethod.Post,
            Url = new Uri("https://api.bgm.tv/v0/search/subjects?limit=10"),
            JsonBody = body,
            BearerToken = Token,
        }, cancellationToken).ConfigureAwait(false);
        var data = json is null ? null : JsonNode.Parse(json)?["data"]?.AsArray();
        return data?.OfType<JsonObject>().Select(ParseCandidate).ToList() ?? [];
    }

    public async Task<MetadataDetails?> GetDetailsAsync(string externalId, CancellationToken cancellationToken = default)
    {
        var json = await http.SendAsync(new MetadataHttp.Request
        {
            Provider = "bangumi",
            Url = new Uri($"https://api.bgm.tv/v0/subjects/{Uri.EscapeDataString(externalId)}"),
            BearerToken = Token,
            CacheFor = TimeSpan.FromDays(7),
        }, cancellationToken).ConfigureAwait(false);
        return json is null || JsonNode.Parse(json) is not JsonObject subject ? null : ParseDetails(subject);
    }

    public string? ParseId(string text) =>
        IdPattern().Match(text.Trim()) is { Success: true } m ? m.Groups[1].Value : null;

    internal static MetadataCandidate ParseCandidate(JsonObject s)
    {
        var name = Str(s, "name") ?? string.Empty;
        var nameCn = Str(s, "name_cn");
        return new MetadataCandidate
        {
            Provider = MetadataProviderId.Bangumi,
            ExternalId = s["id"]!.ToString(),
            Title = string.IsNullOrEmpty(nameCn) ? name : nameCn,
            OriginalTitle = name,
            Titles = [name, .. string.IsNullOrEmpty(nameCn) ? Array.Empty<string>() : [nameCn], .. Info(s, "别名")],
            Year = TitleMatcher.ParseYear(Str(s, "date")),
            Developers = Info(s, "开发"),
            ThumbnailUrl = s["images"]?["common"]?.GetValue<string>() ?? s["images"]?["small"]?.GetValue<string>(),
            IsNsfw = s["nsfw"]?.GetValue<bool>() == true,
            Url = "https://bgm.tv/subject/" + s["id"],
        };
    }

    internal static MetadataDetails ParseDetails(JsonObject s)
    {
        var id = s["id"]!.ToString();
        var name = Str(s, "name") ?? id;
        var nameCn = Str(s, "name_cn");
        var nsfw = s["nsfw"]?.GetValue<bool>() == true;
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(nameCn))
        {
            titles["zh-Hans"] = nameCn;
        }

        return new MetadataDetails
        {
            Provider = MetadataProviderId.Bangumi,
            ExternalId = id,
            Title = string.IsNullOrEmpty(nameCn) ? name : nameCn,
            OriginalTitle = name,
            LocalizedTitles = titles,
            Aliases = Info(s, "别名"),
            Description = MetadataText.Tidy(Str(s, "summary")),
            ReleaseDate = NormalizeDate(Str(s, "date") ?? Info(s, "发行日期").FirstOrDefault()),
            Developers = Info(s, "开发"),
            Publishers = Info(s, "发行"),
            Tags = s["tags"]?.AsArray().OfType<JsonObject>()
                .OrderByDescending(t => t["count"]?.GetValue<int>() ?? 0)
                .Select(t => Str(t, "name"))
                .OfType<string>()
                .Where(t => !Regex.IsMatch(t, @"^\d{4}$", RegexOptions.None, TimeSpan.FromSeconds(1)))
                .Take(10)
                .ToList() ?? [],
            Cover = s["images"]?["large"]?.GetValue<string>() is { Length: > 0 } large
                ? new MediaRef { Url = large, ThumbnailUrl = s["images"]?["common"]?.GetValue<string>(), IsNsfw = nsfw, Source = "Bangumi" }
                : null,
            Url = "https://bgm.tv/subject/" + id,
            Raw = s.ToJsonString(),
        };
    }

    /// <summary>Values of an infobox entry; values are a string or a list of <c>{ "v": … }</c>.</summary>
    private static List<string> Info(JsonObject s, string key)
    {
        var entry = s["infobox"]?.AsArray().OfType<JsonObject>().FirstOrDefault(e => Str(e, "key") == key);
        return entry?["value"] switch
        {
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>()
                .Split(['、', ',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            JsonArray a => a.OfType<JsonObject>().Select(o => o["v"]?.ToString()).OfType<string>().ToList(),
            _ => [],
        };
    }

    private static string? NormalizeDate(string? date) =>
        date is not null && Regex.Match(date, @"^\d{4}(-\d{2}(-\d{2})?)?", RegexOptions.None, TimeSpan.FromSeconds(1)) is { Success: true } m ? m.Value : null;

    private static string? Str(JsonNode node, string name) =>
        node[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?(?:bgm\.tv|bangumi\.tv|chii\.in)/subject/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex IdPattern();
}
