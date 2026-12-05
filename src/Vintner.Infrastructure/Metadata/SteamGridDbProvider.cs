using System.Globalization;
using System.Text.Json.Nodes;
using Vintner.Core.Metadata;

namespace Vintner.Infrastructure.Metadata;

/// <summary>SteamGridDB artwork (docs/modules/06-metadata.md §2.5). Needs the user's own API key.</summary>
internal sealed class SteamGridDbProvider(MetadataHttp http, ICredentialStore credentials) : IArtworkProvider
{
    private const string Api = "https://www.steamgriddb.com/api/v2/";

    private string? Key => credentials.GetValue(CredentialNames.SteamGridDbKey);

    public bool IsAvailable => !string.IsNullOrEmpty(Key);

    public async Task<IReadOnlyList<MediaRef>> GetArtworkAsync(MediaKind kind, int? steamAppId, string title, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return [];
        }

        var gameId = await FindGameAsync(steamAppId, title, cancellationToken).ConfigureAwait(false);
        if (gameId is null)
        {
            return [];
        }

        var path = kind switch
        {
            MediaKind.Cover => $"grids/game/{gameId}?dimensions=600x900,342x482,660x930&nsfw=any&humor=false",
            MediaKind.Hero => $"heroes/game/{gameId}?nsfw=any&humor=false",
            _ => $"logos/game/{gameId}?nsfw=any&humor=false",
        };
        var data = await GetDataAsync(path, cancellationToken).ConfigureAwait(false);
        return data?.AsArray().OfType<JsonObject>()
            .Select(a => new MediaRef
            {
                Url = a["url"]?.GetValue<string>(),
                ThumbnailUrl = a["thumb"]?.GetValue<string>(),
                IsNsfw = a["nsfw"]?.GetValue<bool>() == true,
                Source = "SteamGridDB",
            })
            .Where(m => m.Url is not null)
            .Take(30)
            .ToList() ?? [];
    }

    private async Task<int?> FindGameAsync(int? steamAppId, string title, CancellationToken cancellationToken)
    {
        if (steamAppId is { } appId && await GetDataAsync($"games/steam/{appId}", cancellationToken).ConfigureAwait(false) is JsonObject game)
        {
            return game["id"]?.GetValue<int>();
        }

        // By name only when the title clearly matches, so we never attach artwork of another game.
        var results = await GetDataAsync($"search/autocomplete/{Uri.EscapeDataString(title)}", cancellationToken).ConfigureAwait(false);
        return results?.AsArray().OfType<JsonObject>()
            .Where(r => TitleMatcher.Similarity(title, r["name"]?.GetValue<string>()) >= 0.9)
            .Select(r => r["id"]?.GetValue<int>())
            .FirstOrDefault();
    }

    private async Task<JsonNode?> GetDataAsync(string path, CancellationToken cancellationToken)
    {
        var json = await http.SendAsync(new MetadataHttp.Request
        {
            Provider = "steamgriddb",
            Url = new Uri(Api + path),
            BearerToken = Key,
            CacheFor = TimeSpan.FromDays(1),
        }, cancellationToken).ConfigureAwait(false);
        var root = json is null ? null : JsonNode.Parse(json);
        return root?["success"]?.GetValue<bool>() == true ? root["data"] : null;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"SteamGridDB (available: {IsAvailable})");
}
