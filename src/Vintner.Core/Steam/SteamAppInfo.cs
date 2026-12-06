using System.Globalization;
using System.Text;

namespace Vintner.Core.Steam;

/// <summary>What Steam knows about an app from <c>appcache/appinfo.vdf</c>.</summary>
/// <param name="AppId">The app id.</param>
/// <param name="Type">Lower-case <c>common/type</c>: <c>game</c>, <c>demo</c>, <c>application</c>, <c>tool</c>, <c>music</c>, …</param>
/// <param name="Name">The default (English) name.</param>
/// <param name="LocalizedNames">Names by Steam language (<c>schinese</c>, <c>japanese</c>, …).</param>
public sealed record SteamAppInfo(int AppId, string? Type, string? Name, IReadOnlyDictionary<string, string> LocalizedNames)
{
    /// <summary>Picks the name for a UI culture (e.g. <c>zh-Hans</c>), falling back to the default name.</summary>
    public string? NameFor(string culture) =>
        SteamLanguage.FromCulture(culture) is { } language && LocalizedNames.TryGetValue(language, out var name) && name.Length > 0 ? name : Name;
}

/// <summary>Maps UI cultures to Steam's language names.</summary>
public static class SteamLanguage
{
    public static string? FromCulture(string culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return culture.Contains("Hant", StringComparison.OrdinalIgnoreCase)
                   || culture.EndsWith("TW", StringComparison.OrdinalIgnoreCase)
                   || culture.EndsWith("HK", StringComparison.OrdinalIgnoreCase)
                ? "tchinese"
                : "schinese";
        }

        return culture.Split('-')[0].ToLowerInvariant() switch
        {
            "ja" => "japanese",
            "ko" => "koreana",
            "en" => "english",
            "de" => "german",
            "fr" => "french",
            "ru" => "russian",
            "es" => "spanish",
            "pt" => "brazilian",
            _ => null,
        };
    }
}

/// <summary>
/// Reads the binary <c>appinfo.vdf</c> cache (formats 27–29). The format changes with Steam
/// updates, so every failure returns an empty result and callers fall back to name rules
/// (docs/modules/07-steam.md §2.1).
/// </summary>
public static class SteamAppInfoReader
{
    private const uint Magic27 = 0x07564427;
    private const uint Magic28 = 0x07564428;
    private const uint Magic29 = 0x07564429;

    public static IReadOnlyDictionary<int, SteamAppInfo> Read(string steamRoot, IReadOnlySet<int> appIds)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        var path = Path.Combine(steamRoot, "appcache", "appinfo.vdf");
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Read(stream, appIds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or EndOfStreamException
                                       or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return new Dictionary<int, SteamAppInfo>();
        }
    }

    /// <exception cref="FormatException">Unknown or malformed file.</exception>
    public static IReadOnlyDictionary<int, SteamAppInfo> Read(Stream stream, IReadOnlySet<int> appIds)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(appIds);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var magic = reader.ReadUInt32();
        if (magic is not (Magic27 or Magic28 or Magic29))
        {
            throw new FormatException($"Unsupported appinfo.vdf version 0x{magic:x8}.");
        }

        reader.ReadUInt32(); // universe
        string[]? strings = null;
        if (magic == Magic29)
        {
            var tableOffset = reader.ReadInt64();
            var position = stream.Position;
            stream.Position = tableOffset;
            var count = reader.ReadUInt32();
            strings = new string[count];
            for (var i = 0; i < count; i++)
            {
                strings[i] = ReadCString(reader);
            }

            stream.Position = position;
        }

        var headerSize = magic == Magic27 ? 4 + 4 + 8 + 20 + 4 : 4 + 4 + 8 + 20 + 4 + 20;
        var result = new Dictionary<int, SteamAppInfo>();
        while (result.Count < appIds.Count)
        {
            var appId = reader.ReadUInt32();
            if (appId == 0)
            {
                break;
            }

            var size = reader.ReadUInt32();
            var next = stream.Position + size;
            if (appIds.Contains((int)appId))
            {
                stream.Position += headerSize;
                var root = new KeyValues(string.Empty);
                ReadSection(reader, root, strings);
                result[(int)appId] = ToInfo((int)appId, root);
            }

            stream.Position = next;
        }

        return result;
    }

    private static SteamAppInfo ToInfo(int appId, KeyValues root)
    {
        var common = root["appinfo"]?["common"];
        var localized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in common?["name_localized"]?.Children ?? [])
        {
            if (name.Value is { Length: > 0 } value)
            {
                localized[name.Key] = value;
            }
        }

        return new SteamAppInfo(appId, common?.GetString("type")?.ToLowerInvariant(), common?.GetString("name"), localized);
    }

    /// <summary>Reads binary KeyValues until the end marker; keys are inline strings, or indexes into <paramref name="strings"/>.</summary>
    internal static void ReadSection(BinaryReader reader, KeyValues section, string[]? strings)
    {
        while (true)
        {
            var type = reader.ReadByte();
            if (type is 0x08 or 0x0B)
            {
                return;
            }

            var key = strings is null ? ReadCString(reader) : strings[reader.ReadInt32()];
            switch (type)
            {
                case 0x00:
                    var child = new KeyValues(key);
                    ReadSection(reader, child, strings);
                    section.Add(child);
                    break;
                case 0x01:
                    section.Add(new KeyValues(key, ReadCString(reader)));
                    break;
                case 0x02 or 0x04 or 0x06:
                    section.Add(new KeyValues(key, reader.ReadInt32().ToString(CultureInfo.InvariantCulture)));
                    break;
                case 0x03:
                    section.Add(new KeyValues(key, reader.ReadSingle().ToString(CultureInfo.InvariantCulture)));
                    break;
                case 0x07:
                    section.Add(new KeyValues(key, reader.ReadUInt64().ToString(CultureInfo.InvariantCulture)));
                    break;
                case 0x0A:
                    section.Add(new KeyValues(key, reader.ReadInt64().ToString(CultureInfo.InvariantCulture)));
                    break;
                default:
                    throw new FormatException($"Unknown binary KeyValues type {type}.");
            }
        }
    }

    private static string ReadCString(BinaryReader reader)
    {
        var bytes = new List<byte>(32);
        byte b;
        while ((b = reader.ReadByte()) != 0)
        {
            bytes.Add(b);
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }
}
