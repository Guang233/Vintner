using System.Globalization;

namespace Vintner.Core.Steam;

/// <summary>A Steam account that has logged in on this machine (<c>config/loginusers.vdf</c>).</summary>
public sealed record SteamAccount(long SteamId64, string PersonaName, bool MostRecent)
{
    public const long SteamId64Base = 76561197960265728;

    /// <summary>32-bit account id, the name of the account's <c>userdata</c> directory.</summary>
    public long AccountId => SteamId64 - SteamId64Base;
}

/// <summary>An installed app from <c>steamapps/appmanifest_&lt;appid&gt;.acf</c>.</summary>
public sealed record SteamAppManifest
{
    public required int AppId { get; init; }

    public required string Name { get; init; }

    /// <summary><c>&lt;library&gt;/steamapps/common/&lt;installdir&gt;</c>.</summary>
    public required string InstallDirectory { get; init; }

    public required string LibraryFolder { get; init; }

    public int StateFlags { get; init; }

    public long SizeOnDisk { get; init; }

    public DateTimeOffset? LastUpdated { get; init; }

    /// <summary>StateFlags bit 4: every file is present (it may still be updating).</summary>
    public bool IsFullyInstalled => (StateFlags & 4) != 0;
}

/// <summary>Steam's own play time record for one app (<c>localconfig.vdf</c>).</summary>
public sealed record SteamPlaytime(int AppId, int Minutes, DateTimeOffset? LastPlayed);

/// <summary>Library images cached by the Steam client (<c>appcache/librarycache</c>).</summary>
public sealed record SteamLocalArtwork(string? Cover, string? Hero, string? Logo);

/// <summary>Readers for Steam's text files. All read-only; Steam files are never modified (docs/modules/07-steam.md §7).</summary>
public static class SteamFiles
{
    public static IReadOnlyList<SteamAccount> ReadAccounts(string steamRoot)
    {
        var users = KeyValues.TryParseFile(Path.Combine(steamRoot, "config", "loginusers.vdf"))?["users"];
        var accounts = new List<SteamAccount>();
        foreach (var user in users?.Children ?? [])
        {
            if (long.TryParse(user.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > SteamAccount.SteamId64Base)
            {
                accounts.Add(new SteamAccount(id, user.GetString("PersonaName") ?? user.GetString("AccountName") ?? user.Key, user.GetString("MostRecent") == "1"));
            }
        }

        // Accounts that played but are no longer remembered still have their userdata.
        var userdata = Path.Combine(steamRoot, "userdata");
        if (Directory.Exists(userdata))
        {
            foreach (var dir in Directory.EnumerateDirectories(userdata))
            {
                if (long.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var accountId)
                    && accountId > 0
                    && accounts.All(a => a.AccountId != accountId)
                    && File.Exists(LocalConfigPath(steamRoot, accountId)))
                {
                    accounts.Add(new SteamAccount(accountId + SteamAccount.SteamId64Base, accountId.ToString(CultureInfo.InvariantCulture), false));
                }
            }
        }

        return accounts.OrderByDescending(a => a.MostRecent).ToList();
    }

    public static string LocalConfigPath(string steamRoot, long accountId) =>
        Path.Combine(steamRoot, "userdata", accountId.ToString(CultureInfo.InvariantCulture), "config", "localconfig.vdf");

    /// <summary>Installed apps in one library folder (unparseable manifests are skipped).</summary>
    public static IReadOnlyList<SteamAppManifest> ReadManifests(string libraryFolder)
    {
        var steamapps = Path.Combine(libraryFolder, "steamapps");
        if (!Directory.Exists(steamapps))
        {
            return [];
        }

        var apps = new List<SteamAppManifest>();
        foreach (var file in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
        {
            if (ParseManifest(KeyValues.TryParseFile(file), libraryFolder) is { } app)
            {
                apps.Add(app);
            }
        }

        return apps.OrderBy(a => a.AppId).ToList();
    }

    public static SteamAppManifest? ParseManifest(KeyValues? document, string libraryFolder)
    {
        var state = document?["AppState"];
        if (state is null
            || !int.TryParse(state.GetString("appid"), NumberStyles.None, CultureInfo.InvariantCulture, out var appId)
            || state.GetString("installdir") is not { Length: > 0 } installDir)
        {
            return null;
        }

        return new SteamAppManifest
        {
            AppId = appId,
            Name = state.GetString("name") is { Length: > 0 } name ? name : appId.ToString(CultureInfo.InvariantCulture),
            InstallDirectory = Path.Combine(libraryFolder, "steamapps", "common", installDir),
            LibraryFolder = libraryFolder,
            StateFlags = ParseInt(state.GetString("StateFlags")) ?? 0,
            SizeOnDisk = long.TryParse(state.GetString("SizeOnDisk"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0,
            LastUpdated = FromUnix(state.GetString("LastUpdated")),
        };
    }

    /// <summary>
    /// Play time per app from <c>UserLocalConfigStore/Software/Valve/Steam/apps</c>
    /// (docs/modules/07-steam.md §5.1). Returns null when the file is missing or unreadable.
    /// </summary>
    public static IReadOnlyDictionary<int, SteamPlaytime>? ReadPlaytime(string steamRoot, long accountId)
    {
        var document = KeyValues.TryParseFile(LocalConfigPath(steamRoot, accountId));
        if (document is null)
        {
            return null;
        }

        var apps = document["UserLocalConfigStore"]?["Software"]?["Valve"]?["Steam"]?["apps"];
        var result = new Dictionary<int, SteamPlaytime>();
        foreach (var app in apps?.Children ?? [])
        {
            if (!int.TryParse(app.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var appId))
            {
                continue;
            }

            var minutes = ParseInt(app.GetString("Playtime"));
            var lastPlayed = FromUnix(app.GetString("LastPlayed"));
            if (minutes is > 0 || lastPlayed is not null)
            {
                result[appId] = new SteamPlaytime(appId, minutes ?? 0, lastPlayed);
            }
        }

        return result;
    }

    /// <summary>
    /// Finds cached library images. Old clients store flat <c>&lt;appid&gt;_library_600x900.jpg</c>
    /// files, newer ones an <c>&lt;appid&gt;/</c> directory (possibly with hashed sub-directories);
    /// localized images carry a language suffix (<c>library_600x900_schinese.jpg</c>).
    /// </summary>
    /// <param name="steamRoot">The Steam root.</param>
    /// <param name="appId">The app.</param>
    /// <param name="language">Preferred Steam language (e.g. <c>schinese</c>), or null.</param>
    public static SteamLocalArtwork FindLocalArtwork(string steamRoot, int appId, string? language = null)
    {
        var cache = Path.Combine(steamRoot, "appcache", "librarycache");
        var id = appId.ToString(CultureInfo.InvariantCulture);
        var dir = Path.Combine(cache, id);
        var names = new List<string>();
        try
        {
            if (Directory.Exists(dir))
            {
                names.AddRange(Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories));
            }

            if (Directory.Exists(cache))
            {
                names.AddRange(Directory.EnumerateFiles(cache, id + "_*"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SteamLocalArtwork(null, null, null);
        }

        // Base name without the flat-layout "<appid>_" prefix.
        var files = names
            .Select(f => (Path: f, Name: Path.GetFileNameWithoutExtension(f) is var n && n.StartsWith(id + "_", StringComparison.Ordinal) ? n[(id.Length + 1)..] : n))
            .ToList();

        string? Find(params string[] kinds)
        {
            foreach (var kind in kinds)
            {
                var exact = language is null ? null : files.FirstOrDefault(f => f.Name.Equals(kind + "_" + language, StringComparison.OrdinalIgnoreCase)).Path;
                var plain = files.FirstOrDefault(f => f.Name.Equals(kind, StringComparison.OrdinalIgnoreCase)).Path;
                var localized = files.FirstOrDefault(f => IsLocalizedVariant(f.Name, kind)).Path;
                if ((exact ?? plain ?? localized) is { } match)
                {
                    return match;
                }
            }

            return null;
        }

        return new SteamLocalArtwork(
            Find("library_600x900_2x", "library_600x900", "library_capsule"),
            Find("library_hero"),
            Find("logo"));
    }

    /// <summary><c>library_hero_schinese</c> is a variant of <c>library_hero</c>; <c>library_hero_blur</c> is not.</summary>
    private static bool IsLocalizedVariant(string name, string kind) =>
        name.StartsWith(kind + "_", StringComparison.OrdinalIgnoreCase)
        && name[(kind.Length + 1)..] is var suffix
        && suffix.All(char.IsAsciiLetterLower)
        && suffix is not ("blur" or "2x");

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static DateTimeOffset? FromUnix(string? value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
}
