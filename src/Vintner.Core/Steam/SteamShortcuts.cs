using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Vintner.Core.Detection;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;

namespace Vintner.Core.Steam;

/// <summary>A "non-Steam game" added to Steam (<c>userdata/&lt;id&gt;/config/shortcuts.vdf</c>).</summary>
public sealed record SteamShortcut
{
    /// <summary>Unsigned 32-bit shortcut id; names the compatdata and grid files.</summary>
    public required uint AppId { get; init; }

    public required string Name { get; init; }

    public required string Executable { get; init; }

    public string? StartDirectory { get; init; }

    public string? LaunchOptions { get; init; }

    /// <summary>Compatibility tool chosen in Steam (<c>config.vdf</c> CompatToolMapping), e.g. <c>GE-Proton10-34</c>.</summary>
    public string? CompatTool { get; init; }

    /// <summary><c>steamapps/compatdata/&lt;appid&gt;</c> when it contains a prefix.</summary>
    public string? CompatDataPath { get; init; }

    public required string SteamRoot { get; init; }

    public required long AccountId { get; init; }

    public bool ExecutableExists => File.Exists(Executable);
}

/// <summary>
/// Reads Steam's non-Steam games and migrates them to the library, reusing their Proton
/// prefix (docs/modules/01-library.md §6). Steam's files are never modified.
/// </summary>
public sealed partial class SteamShortcutImporter(
    SteamService steam,
    LibraryService library,
    MetadataService metadata,
    ILogger<SteamShortcutImporter> logger,
    PrefixService? prefixes = null,
    RunnerService? runners = null)
{
    private readonly ILogger<SteamShortcutImporter> _logger = logger;

    /// <summary>All shortcuts of all local accounts.</summary>
    public async Task<IReadOnlyList<SteamShortcut>> GetShortcutsAsync(CancellationToken cancellationToken = default)
    {
        var scan = steam.LastScan ?? await steam.ScanAsync(cancellationToken).ConfigureAwait(false);
        return await Task.Run(
            () => scan.Installs
                .SelectMany(install => scan.Accounts.SelectMany(account => Read(install.Root, account.AccountId)))
                .DistinctBy(s => (s.AppId, s.Executable))
                .ToList(),
            cancellationToken).ConfigureAwait(false);
    }

    public static IReadOnlyList<SteamShortcut> Read(string steamRoot, long accountId)
    {
        var file = Path.Combine(steamRoot, "userdata", accountId.ToString(CultureInfo.InvariantCulture), "config", "shortcuts.vdf");
        var root = ReadBinary(file);
        var mapping = KeyValues.TryParseFile(Path.Combine(steamRoot, "config", "config.vdf"))
            ?["InstallConfigStore"]?["Software"]?["Valve"]?["Steam"]?["CompatToolMapping"];
        var libraries = SteamLocator.LibraryFolders(steamRoot);
        var result = new List<SteamShortcut>();
        foreach (var entry in root?["shortcuts"]?.Children ?? [])
        {
            if (entry.GetString("Exe") is not { Length: > 0 } exe
                || !int.TryParse(entry.GetString("appid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var signed))
            {
                continue;
            }

            var appId = unchecked((uint)signed);
            var id = appId.ToString(CultureInfo.InvariantCulture);
            var compatData = libraries
                .Select(l => Path.Combine(l, "steamapps", "compatdata", id))
                .FirstOrDefault(PrefixLayout.IsInitialized);
            result.Add(new SteamShortcut
            {
                AppId = appId,
                Name = entry.GetString("AppName") is { Length: > 0 } name ? name : Path.GetFileNameWithoutExtension(Unquote(exe)),
                Executable = Unquote(exe),
                StartDirectory = entry.GetString("StartDir") is { Length: > 0 } dir ? Unquote(dir) : null,
                LaunchOptions = entry.GetString("LaunchOptions") is { Length: > 0 } options ? options : null,
                CompatTool = mapping?[id]?.GetString("name") is { Length: > 0 } tool ? tool : null,
                CompatDataPath = compatData,
                SteamRoot = steamRoot,
                AccountId = accountId,
            });
        }

        return result;
    }

    /// <summary>Parses a binary KeyValues file such as <c>shortcuts.vdf</c>; null when missing or invalid.</summary>
    public static KeyValues? ReadBinary(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            var root = new KeyValues(string.Empty);
            SteamAppInfoReader.ReadSection(reader, root, null);
            return root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>Adds a shortcut as a game; its compatdata prefix is reused when <paramref name="reusePrefix"/> is set.</summary>
    public async Task<Game> ImportAsync(SteamShortcut shortcut, bool reusePrefix, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        var info = ExecutableInspector.Inspect(shortcut.Executable);
        var kind = GameDetector.KindFor(info, OperatingSystem.IsWindows());
        var template = shortcut.LaunchOptions?.Contains(CommandTemplate.Placeholder, StringComparison.Ordinal) == true ? shortcut.LaunchOptions : null;
        var game = await library.AddAsync(new AddGameRequest
        {
            Title = shortcut.Name,
            Kind = kind,
            InstallDirectory = shortcut.StartDirectory is { } start && Directory.Exists(start) ? start : Path.GetDirectoryName(shortcut.Executable)!,
            MainExecutable = shortcut.Executable,
            Arguments = template is null ? shortcut.LaunchOptions : null,
        }, cancellationToken).ConfigureAwait(false);

        if (template is not null && game.DefaultProfile is { } profile)
        {
            profile.Settings = profile.Settings with { CommandTemplate = template };
            await library.UpdateAsync(game, cancellationToken).ConfigureAwait(false);
        }

        if (kind == GameKind.Translated && reusePrefix && shortcut.CompatDataPath is { } compatData && prefixes is not null)
        {
            var prefix = await prefixes.RegisterExternalAsync(shortcut.Name, compatData, RunnerFor(shortcut.CompatTool), cancellationToken).ConfigureAwait(false);
            await prefixes.AttachAsync(prefix, game, cancellationToken).ConfigureAwait(false);
        }

        await ImportGridAsync(shortcut, game.Id, cancellationToken).ConfigureAwait(false);
        LogImported(shortcut.Name, shortcut.AppId);
        return game;
    }

    /// <summary>Custom images set in Steam: <c>&lt;id&gt;p</c> (cover), <c>&lt;id&gt;_hero</c>, <c>&lt;id&gt;_logo</c>.</summary>
    private async Task ImportGridAsync(SteamShortcut shortcut, Guid gameId, CancellationToken cancellationToken)
    {
        var grid = Path.Combine(shortcut.SteamRoot, "userdata", shortcut.AccountId.ToString(CultureInfo.InvariantCulture), "config", "grid");
        if (!Directory.Exists(grid))
        {
            return;
        }

        var id = shortcut.AppId.ToString(CultureInfo.InvariantCulture);
        foreach (var (kind, name) in new[] { (MediaKind.Cover, id + "p"), (MediaKind.Hero, id + "_hero"), (MediaKind.Logo, id + "_logo") })
        {
            var file = Directory.EnumerateFiles(grid, name + ".*").FirstOrDefault(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp");
            if (file is null)
            {
                continue;
            }

            try
            {
                await metadata.SetArtworkAsync(gameId, kind, new MediaRef { LocalPath = file, Source = "SteamGrid" }, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                LogArtworkFailed(ex, file);
            }
        }
    }

    /// <summary>Maps Steam's tool name to a runner: the tool directory name, or a Proton version.</summary>
    private RunnerRef RunnerFor(string? tool)
    {
        if (tool is null || runners is null)
        {
            return RunnerRef.Default;
        }

        if (runners.Runners.Count == 0)
        {
            runners.Refresh();
        }

        var exact = runners.Runners.FirstOrDefault(r => string.Equals(Path.GetFileName(r.Path), tool, StringComparison.OrdinalIgnoreCase)
                                                        || string.Equals(r.DisplayName, tool, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return RunnerRef.Exact(exact.Id);
        }

        // Steam's own tools are named proton_9, proton_experimental, …; "… Latest" names follow a family.
        if (tool.EndsWith(" Latest", StringComparison.OrdinalIgnoreCase))
        {
            var family = tool[..^" Latest".Length].Replace("Proton-GE", "GE-Proton", StringComparison.OrdinalIgnoreCase);
            if (runners.Runners.Any(r => string.Equals(r.Family, family, StringComparison.OrdinalIgnoreCase)))
            {
                return RunnerRef.Latest(runners.Runners.First(r => string.Equals(r.Family, family, StringComparison.OrdinalIgnoreCase)).Family);
            }
        }

        return RunnerRef.Default;
    }

    private static string Unquote(string value) => value.Trim().Trim('"');

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported non-Steam game {Name} ({AppId})")]
    private partial void LogImported(string name, uint appId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not import Steam grid image {File}")]
    private partial void LogArtworkFailed(Exception exception, string file);
}
