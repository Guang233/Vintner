using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Platform;
using Vintner.Core.Settings;

namespace Vintner.Core.Prefixes;

/// <summary>What is wrong with a template the user edited.</summary>
public enum TemplateProblem
{
    NameMissing,
    NameTooLong,
    LocaleInvalid,
    VerbInvalid,
    VariableInvalid,
}

/// <summary>
/// The built-in templates and the user's own (docs/modules/03-prefix.md §4.1). The user's are
/// kept in <c>&lt;config&gt;/templates.json</c>; a template exported to a file has the same format,
/// so it can be shared and imported elsewhere.
/// </summary>
public sealed partial class PrefixTemplateService : IDisposable
{
    public const string FileName = "templates.json";
    public const int MaxNameLength = 64;
    private const string UserIdPrefix = "user-";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly ISettingsService _settings;
    private readonly ILogger<PrefixTemplateService> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private List<PrefixTemplate> _user = [];

    public PrefixTemplateService(IAppPaths paths, ISettingsService settings, ILogger<PrefixTemplateService> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.ConfigDirectory, FileName);
        _settings = settings;
        _logger = logger;
        Load();
    }

    public void Dispose() => _writeLock.Dispose();

    /// <summary>Raised after the user's templates changed (on the calling thread).</summary>
    public event EventHandler? Changed;

    /// <summary>The user's own templates, in the order they were created.</summary>
    public IReadOnlyList<PrefixTemplate> User => _user;

    /// <summary>Built-in templates first, then the user's.</summary>
    public IReadOnlyList<PrefixTemplate> All => [.. PrefixTemplate.BuiltIn, .. _user];

    public PrefixTemplate? Find(string? id) => id is null ? null : All.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// The template a visual novel gets: the one chosen in the settings, or Galgame (Japanese or
    /// Chinese) picked from the title when none is chosen or it was deleted.
    /// </summary>
    public PrefixTemplate ForVisualNovel(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return ForVisualNovel(game.Title, game.InstallDirectory, game.DefaultProfile?.Executable);
    }

    /// <inheritdoc cref="ForVisualNovel(Game)"/>
    public PrefixTemplate ForVisualNovel(string title, string installDirectory, string? executable = null) =>
        Find(_settings.Current.Fonts.GalgameTemplateId) ?? PrefixTemplate.SuggestGalgame(title, installDirectory, executable);

    /// <summary>A new template of the user's with <paramref name="source"/>'s settings (a built-in one, or one of their own).</summary>
    public static PrefixTemplate CopyOf(PrefixTemplate source, string name)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source with { Id = string.Empty, Name = name };
    }

    /// <summary>
    /// A new template with a prefix's current settings: its locale, the font set of the template
    /// it got, the winetricks verbs installed in it and its environment variables.
    /// </summary>
    public PrefixTemplate FromPrefix(Prefix prefix, IReadOnlyList<string> installedVerbs, string name)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(installedVerbs);
        var environment = prefix.Settings.Environment?
            .Where(e => e.Value is not null)
            .ToDictionary(e => e.Key, e => e.Value!, StringComparer.Ordinal);
        return new PrefixTemplate(
            string.Empty,
            prefix.Settings.Locale,
            Find(prefix.TemplateId)?.Fonts ?? (prefix.FontReplacements.Count > 0 ? GuessFonts(prefix) : FontReplacementSet.None),
            [.. installedVerbs.Distinct(StringComparer.Ordinal)],
            name,
            environment is { Count: > 0 } ? environment : null);
    }

    // Replacing Chinese font names is what the Chinese set adds over the Japanese one.
    private static FontReplacementSet GuessFonts(Prefix prefix) =>
        prefix.FontReplacements.Keys.Any(k => FontReplacements.Chinese.Contains(k, StringComparer.Ordinal))
            ? FontReplacementSet.Chinese
            : FontReplacementSet.Japanese;

    public static IReadOnlyList<TemplateProblem> Validate(PrefixTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var problems = new List<TemplateProblem>();
        if (string.IsNullOrWhiteSpace(template.Name))
        {
            problems.Add(TemplateProblem.NameMissing);
        }
        else if (template.Name.Trim().Length > MaxNameLength)
        {
            problems.Add(TemplateProblem.NameTooLong);
        }

        if (template.Locale is { } locale && !LocalePattern().IsMatch(locale))
        {
            problems.Add(TemplateProblem.LocaleInvalid);
        }

        if (template.Verbs.Any(v => !VerbPattern().IsMatch(v)))
        {
            problems.Add(TemplateProblem.VerbInvalid);
        }

        if (template.Environment?.Keys.Any(k => !VariablePattern().IsMatch(k)) == true)
        {
            problems.Add(TemplateProblem.VariableInvalid);
        }

        return problems;
    }

    /// <summary>
    /// Adds a template of the user's (empty <see cref="PrefixTemplate.Id"/>) or replaces one; returns
    /// it as saved. Built-in templates cannot be saved: copy them first.
    /// </summary>
    public async Task<PrefixTemplate> SaveAsync(PrefixTemplate template, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (template.IsBuiltIn)
        {
            throw new InvalidOperationException($"The built-in template {template.Id} cannot be changed.");
        }

        if (Validate(template) is [var problem, ..])
        {
            throw new ArgumentException($"Template is not valid: {problem}", nameof(template));
        }

        var saved = Normalize(template.Id.Length == 0 ? template with { Id = NewId() } : template);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var list = _user.ToList();
            var index = list.FindIndex(t => t.Id == saved.Id);
            if (index >= 0)
            {
                list[index] = saved;
            }
            else
            {
                list.Add(saved);
            }

            await WriteAsync(_path, list, cancellationToken).ConfigureAwait(false);
            _user = list;
        }
        finally
        {
            _writeLock.Release();
        }

        LogSaved(saved.Name, saved.Id);
        Changed?.Invoke(this, EventArgs.Empty);
        return saved;
    }

    /// <summary>
    /// Deletes a template of the user's. Prefixes it was applied to keep their settings; the
    /// visual novel setting falls back to the automatic choice.
    /// </summary>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        PrefixTemplate? removed;
        try
        {
            removed = _user.FirstOrDefault(t => t.Id == id);
            if (removed is null)
            {
                return;
            }

            var list = _user.Where(t => t.Id != id).ToList();
            await WriteAsync(_path, list, cancellationToken).ConfigureAwait(false);
            _user = list;
        }
        finally
        {
            _writeLock.Release();
        }

        if (_settings.Current.Fonts.GalgameTemplateId == id)
        {
            await _settings.UpdateAsync(s => s with { Fonts = s.Fonts with { GalgameTemplateId = null } }, cancellationToken).ConfigureAwait(false);
        }

        LogDeleted(removed.Name, id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes one template to a file to share.</summary>
    public static Task ExportAsync(PrefixTemplate template, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        return WriteAsync(path, [template.IsBuiltIn ? template with { Name = template.Name ?? template.Id } : template], cancellationToken);
    }

    /// <summary>
    /// Adds the templates in an exported file (or another installation's <c>templates.json</c>) as
    /// new templates of the user's. Invalid entries are skipped; throws <see cref="InvalidDataException"/>
    /// when the file is not a template file.
    /// </summary>
    public async Task<IReadOnlyList<PrefixTemplate>> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var read = await ReadAsync(path, cancellationToken).ConfigureAwait(false)
                   ?? throw new InvalidDataException($"{path} is not a Vintner template file.");
        var imported = new List<PrefixTemplate>();
        foreach (var template in read)
        {
            var copy = template with { Id = string.Empty, Name = template.Name ?? template.Id };
            if (Validate(copy).Count > 0)
            {
                LogSkipped(path, template.Name ?? template.Id);
                continue;
            }

            imported.Add(await SaveAsync(copy, cancellationToken).ConfigureAwait(false));
        }

        return imported;
    }

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            using var stream = File.OpenRead(_path);
            var file = JsonSerializer.Deserialize<TemplateFile>(stream, Json);
            _user = (file?.Templates ?? [])
                .Select(Convert)
                .Where(t => t.Id.StartsWith(UserIdPrefix, StringComparison.Ordinal) && Validate(t).Count == 0)
                .DistinctBy(t => t.Id)
                .ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            var aside = $"{_path}.corrupt-{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}";
            try
            {
                File.Move(_path, aside, overwrite: true);
            }
            catch (IOException)
            {
                aside = _path;
            }

            LogCorrupt(ex, aside);
        }
    }

    private static async Task<IReadOnlyList<PrefixTemplate>?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            var file = await JsonSerializer.DeserializeAsync<TemplateFile>(stream, Json, cancellationToken).ConfigureAwait(false);
            return file?.Templates?.Select(Convert).ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task WriteAsync(string path, IReadOnlyList<PrefixTemplate> templates, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        var file = new TemplateFile(TemplateFile.CurrentVersion, [.. templates.Select(Convert)]);
        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, file, Json, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, path, overwrite: true);
    }

    private static PrefixTemplate Normalize(PrefixTemplate template) => template with
    {
        Name = template.Name?.Trim(),
        Locale = string.IsNullOrWhiteSpace(template.Locale) ? null : template.Locale.Trim(),
        Verbs = [.. template.Verbs.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal)],
        Environment = template.Environment is { Count: > 0 } environment ? new Dictionary<string, string>(environment, StringComparer.Ordinal) : null,
    };

    private static string NewId() => UserIdPrefix + System.Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    private static PrefixTemplate Convert(TemplateEntry e) =>
        new(e.Id ?? string.Empty, e.Locale, e.Fonts, e.Verbs ?? [], e.Name, e.Environment);

    private static TemplateEntry Convert(PrefixTemplate t) =>
        new(t.Id, t.Name, t.Locale, t.Fonts, t.Verbs.Count > 0 ? [.. t.Verbs] : null, t.Environment is { Count: > 0 } env ? new Dictionary<string, string>(env, StringComparer.Ordinal) : null);

    private sealed record TemplateFile(int Version, List<TemplateEntry>? Templates)
    {
        public const int CurrentVersion = 1;
    }

    private sealed record TemplateEntry(
        string? Id,
        string? Name,
        string? Locale,
        FontReplacementSet Fonts,
        List<string>? Verbs,
        Dictionary<string, string>? Environment);

    // ja_JP.UTF-8, zh_CN.utf8, C.UTF-8, sr_RS@latin.
    [GeneratedRegex(@"^(?:C|POSIX|[a-z]{2,3}_[A-Z]{2})(?:\.[A-Za-z0-9-]+)?(?:@[A-Za-z0-9]+)?$")]
    private static partial Regex LocalePattern();

    // winetricks verbs and settings: quartz, vcrun2008, win10, renderer=vulkan.
    [GeneratedRegex(@"^[A-Za-z0-9_.+-]+(?:=[A-Za-z0-9_.+-]+)?$")]
    private static partial Regex VerbPattern();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex VariablePattern();

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved template \"{Name}\" ({Id})")]
    private partial void LogSaved(string? name, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted template \"{Name}\" ({Id})")]
    private partial void LogDeleted(string? name, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped template \"{Name}\" in {Path}: it is not valid")]
    private partial void LogSkipped(string path, string name);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The templates file could not be read and was moved to {Path}; the user's templates are empty")]
    private partial void LogCorrupt(Exception exception, string path);
}
