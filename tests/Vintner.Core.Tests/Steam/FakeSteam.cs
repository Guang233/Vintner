using System.Globalization;
using System.Text;

namespace Vintner.Tests.Common;

/// <summary>Builds a fake Steam installation (text VDF files, library cache, binary appinfo.vdf).</summary>
internal sealed class FakeSteam
{
    private readonly List<string> _libraries = [];
    private readonly Dictionary<long, (string Persona, bool MostRecent)> _accounts = [];
    private readonly Dictionary<long, Dictionary<int, (int Minutes, DateTimeOffset LastPlayed)>> _playtime = [];

    public FakeSteam(string root)
    {
        Root = root;
        Directory.CreateDirectory(Path.Combine(root, "steamapps"));
        Directory.CreateDirectory(Path.Combine(root, "config"));
        WriteLibraryFolders();
    }

    public string Root { get; }

    public string AddLibrary(string path)
    {
        Directory.CreateDirectory(Path.Combine(path, "steamapps"));
        _libraries.Add(path);
        WriteLibraryFolders();
        return path;
    }

    public string AddApp(int appId, string name, string? library = null, int stateFlags = 4, long size = 1 << 30)
    {
        library ??= Root;
        var installDir = name.Replace(':', '_');
        Directory.CreateDirectory(Path.Combine(library, "steamapps", "common", installDir));
        File.WriteAllText(ManifestPath(library, appId), $$"""
            "AppState"
            {
            	"appid"		"{{appId}}"
            	"Universe"		"1"
            	"name"		"{{name}}"
            	"StateFlags"		"{{stateFlags}}"
            	"installdir"		"{{installDir}}"
            	"LastUpdated"		"1700000000"
            	"SizeOnDisk"		"{{size}}"
            	"InstalledDepots"
            	{
            		"{{appId + 1}}"
            		{
            			"manifest"		"123"
            		}
            	}
            }
            """);
        return Path.Combine(library, "steamapps", "common", installDir);
    }

    public void RemoveApp(int appId, string? library = null) => File.Delete(ManifestPath(library ?? Root, appId));

    public void AddAccount(long accountId, string persona, bool mostRecent = true)
    {
        _accounts[accountId] = (persona, mostRecent);
        var sb = new StringBuilder("\"users\"\n{\n");
        foreach (var (id, (name, recent)) in _accounts)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\t\"{id + 76561197960265728}\"\n\t{{\n\t\t\"AccountName\"\t\t\"login{id}\"\n\t\t\"PersonaName\"\t\t\"{name}\"\n\t\t\"MostRecent\"\t\t\"{(recent ? 1 : 0)}\"\n\t}}\n");
        }

        File.WriteAllText(Path.Combine(Root, "config", "loginusers.vdf"), sb.Append("}\n").ToString());
        Directory.CreateDirectory(Path.Combine(Root, "userdata", accountId.ToString(CultureInfo.InvariantCulture), "config"));
    }

    public void SetPlaytime(long accountId, int appId, int minutes, DateTimeOffset lastPlayed)
    {
        if (!_playtime.TryGetValue(accountId, out var apps))
        {
            _playtime[accountId] = apps = [];
        }

        apps[appId] = (minutes, lastPlayed);
        var sb = new StringBuilder("\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n");
        sb.Append("\t\t\t\t\t\"7\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"cloud\"\n\t\t\t\t\t\t{\n\t\t\t\t\t\t\t\"last_sync_state\"\t\t\"synchronized\"\n\t\t\t\t\t\t}\n\t\t\t\t\t}\n");
        foreach (var (id, (m, last)) in apps)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\t\t\t\t\t\"{id}\"\n\t\t\t\t\t{{\n\t\t\t\t\t\t\"LastPlayed\"\t\t\"{last.ToUnixTimeSeconds()}\"\n\t\t\t\t\t\t\"Playtime\"\t\t\"{m}\"\n\t\t\t\t\t}}\n");
        }

        sb.Append("\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n");
        var dir = Path.Combine(Root, "userdata", accountId.ToString(CultureInfo.InvariantCulture), "config");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "localconfig.vdf"), sb.ToString());
    }

    /// <summary>Creates an image file in <c>appcache/librarycache</c> at the given relative path.</summary>
    public string AddArtwork(string relativePath)
    {
        var path = Path.Combine(Root, "appcache", "librarycache", relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0xFF, 0xD8, 0xFF]);
        return path;
    }

    /// <summary>Writes the binary <c>userdata/&lt;account&gt;/config/shortcuts.vdf</c> (non-Steam games).</summary>
    public void WriteShortcuts(long accountId, params (int AppId, string Name, string Exe, string StartDir, string Options)[] entries)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Key(byte type, string key)
        {
            w.Write(type);
            w.Write(Encoding.UTF8.GetBytes(key));
            w.Write((byte)0);
        }

        void Text(string key, string value)
        {
            Key(1, key);
            w.Write(Encoding.UTF8.GetBytes(value));
            w.Write((byte)0);
        }

        Key(0, "shortcuts");
        for (var i = 0; i < entries.Length; i++)
        {
            var (appId, name, exe, start, options) = entries[i];
            Key(0, i.ToString(CultureInfo.InvariantCulture));
            Key(2, "appid");
            w.Write(appId);
            Text("AppName", name);
            Text("Exe", exe);
            Text("StartDir", start);
            Text("LaunchOptions", options);
            Key(0, "tags");
            w.Write((byte)8);
            w.Write((byte)8);
        }

        w.Write((byte)8);
        w.Write((byte)8);
        var dir = Path.Combine(Root, "userdata", accountId.ToString(CultureInfo.InvariantCulture), "config");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "shortcuts.vdf"), ms.ToArray());
    }

    /// <summary>Writes <c>appcache/appinfo.vdf</c> in format 28 or 29.</summary>
    public void WriteAppInfo(IEnumerable<(int AppId, string Type, string Name, IReadOnlyDictionary<string, string>? Localized)> apps, int version = 29)
    {
        Directory.CreateDirectory(Path.Combine(Root, "appcache"));
        using var stream = File.Create(Path.Combine(Root, "appcache", "appinfo.vdf"));
        WriteAppInfo(stream, apps, version);
    }

    public static void WriteAppInfo(Stream stream, IEnumerable<(int AppId, string Type, string Name, IReadOnlyDictionary<string, string>? Localized)> apps, int version)
    {
        var strings = new List<string>();
        int Key(string s)
        {
            var i = strings.IndexOf(s);
            if (i < 0)
            {
                strings.Add(s);
                i = strings.Count - 1;
            }

            return i;
        }

        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(version == 29 ? 0x07564429u : 0x07564428u);
        writer.Write(1u);
        var tableOffsetPosition = stream.Position;
        if (version == 29)
        {
            writer.Write(0L);
        }

        foreach (var (appId, type, name, localized) in apps)
        {
            using var body = new MemoryStream();
            using (var w = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
            {
                void WriteKey(string key)
                {
                    if (version == 29)
                    {
                        w.Write(Key(key));
                    }
                    else
                    {
                        w.Write(Encoding.UTF8.GetBytes(key));
                        w.Write((byte)0);
                    }
                }

                void Section(string key)
                {
                    w.Write((byte)0);
                    WriteKey(key);
                }

                void Text(string key, string value)
                {
                    w.Write((byte)1);
                    WriteKey(key);
                    w.Write(Encoding.UTF8.GetBytes(value));
                    w.Write((byte)0);
                }

                w.Write(new byte[4 + 4 + 8 + 20 + 4 + 20]); // state, last updated, token, sha1, change number, binary sha1
                Section("appinfo");
                w.Write((byte)2);
                WriteKey("appid");
                w.Write(appId);
                Section("common");
                Text("name", name);
                Text("type", type);
                w.Write((byte)7);
                WriteKey("gameid");
                w.Write((ulong)appId);
                if (localized is not null)
                {
                    Section("name_localized");
                    foreach (var (language, value) in localized)
                    {
                        Text(language, value);
                    }

                    w.Write((byte)8);
                }

                w.Write((byte)8); // common
                w.Write((byte)8); // appinfo
                w.Write((byte)8); // root
            }

            writer.Write(appId);
            writer.Write((uint)body.Length);
            writer.Write(body.ToArray());
        }

        writer.Write(0u);
        if (version == 29)
        {
            var tableOffset = stream.Position;
            writer.Write((uint)strings.Count);
            foreach (var s in strings)
            {
                writer.Write(Encoding.UTF8.GetBytes(s));
                writer.Write((byte)0);
            }

            stream.Position = tableOffsetPosition;
            writer.Write(tableOffset);
            stream.Position = stream.Length;
        }
    }

    private static string ManifestPath(string library, int appId) =>
        Path.Combine(library, "steamapps", $"appmanifest_{appId.ToString(CultureInfo.InvariantCulture)}.acf");

    private void WriteLibraryFolders()
    {
        var sb = new StringBuilder("\"libraryfolders\"\n{\n");
        var all = new[] { Root }.Concat(_libraries).ToList();
        for (var i = 0; i < all.Count; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\t\"{i}\"\n\t{{\n\t\t\"path\"\t\t\"{all[i].Replace("\\", "\\\\", StringComparison.Ordinal)}\"\n\t\t\"label\"\t\t\"\"\n\t\t\"apps\"\n\t\t{{\n\t\t}}\n\t}}\n");
        }

        File.WriteAllText(Path.Combine(Root, "steamapps", "libraryfolders.vdf"), sb.Append("}\n").ToString());
    }
}
