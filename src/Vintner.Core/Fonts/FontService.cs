using Microsoft.Extensions.Logging;
using Vintner.Core.Platform;
using Vintner.Core.Settings;

namespace Vintner.Core.Fonts;

/// <summary>A font chosen for a Wine font replacement: the file and the face's family name.</summary>
public sealed record FontChoice(string Path, string Family);

/// <summary>The fonts used by the Galgame templates (docs/modules/03-prefix.md §6).</summary>
public sealed record FontChoices(FontChoice? JapaneseSans, FontChoice? JapaneseSerif, FontChoice? Chinese);

/// <summary>Where system fonts live on this platform.</summary>
public sealed record FontDirectories(IReadOnlyList<string> System);

/// <summary>A CJK font available to Vintner.</summary>
public sealed record FontEntry(FontFileInfo Info, bool IsInLibrary);

/// <summary>
/// The user's font library (<c>&lt;data&gt;/fonts</c>) plus CJK fonts already installed on the
/// system, and the fonts picked for Japanese and Chinese replacements. Vintner ships no fonts.
/// </summary>
public sealed partial class FontService : IDisposable
{
    private static readonly string[] WeightWords =
        ["Thin", "ExtraLight", "Extra Light", "UltraLight", "Light", "DemiLight", "Medium", "SemiBold", "Semi Bold", "DemiBold", "Bold", "ExtraBold", "Heavy", "Black", "Italic", "Oblique"];

    private readonly FontDirectories _directories;
    private readonly ISettingsService _settings;
    private readonly ILogger<FontService> _logger;
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private IReadOnlyList<FontEntry>? _cache;

    public FontService(IAppPaths paths, FontDirectories directories, ISettingsService settings, ILogger<FontService> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        LibraryDirectory = Path.Combine(paths.DataDirectory, "fonts");
        _directories = directories;
        _settings = settings;
        _logger = logger;
    }

    public string LibraryDirectory { get; }

    public void Dispose() => _scanLock.Dispose();

    /// <summary>CJK fonts in the library and on the system (cached; <paramref name="refresh"/> rescans).</summary>
    public async Task<IReadOnlyList<FontEntry>> GetFontsAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        await _scanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache is null || refresh)
            {
                _cache = await Task.Run(Scan, cancellationToken).ConfigureAwait(false);
            }

            return _cache;
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private List<FontEntry> Scan()
    {
        var result = new List<FontEntry>();
        foreach (var (directory, inLibrary) in _directories.System.Select(d => (d, false)).Prepend((LibraryDirectory, true)))
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(FontReader.IsFontFile)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (FontReader.TryRead(file) is { } info && (inLibrary || info.SupportsJapanese || info.SupportsChinese))
                {
                    result.Add(new FontEntry(info, inLibrary));
                }
            }
        }

        LogScanned(result.Count);
        return result;
    }

    /// <summary>Copies font files into the library. Files that are not fonts are skipped.</summary>
    /// <returns>The imported fonts.</returns>
    public async Task<IReadOnlyList<FontFileInfo>> ImportAsync(IEnumerable<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        Directory.CreateDirectory(LibraryDirectory);
        var imported = new List<FontFileInfo>();
        foreach (var file in files)
        {
            if (FontReader.TryRead(file) is null)
            {
                continue;
            }

            var target = Path.Combine(LibraryDirectory, Path.GetFileName(file));
            for (var i = 2; File.Exists(target); i++)
            {
                target = Path.Combine(LibraryDirectory, $"{Path.GetFileNameWithoutExtension(file)}-{i}{Path.GetExtension(file)}");
            }

            await using (var source = File.OpenRead(file))
            await using (var destination = File.Create(target))
            {
                await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            }

            imported.Add(FontReader.TryRead(target)!);
        }

        await GetFontsAsync(refresh: true, cancellationToken).ConfigureAwait(false);
        return imported;
    }

    /// <summary>Removes a font from the library (system fonts are never touched).</summary>
    public async Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.GetFullPath(LibraryDirectory) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only fonts in the library can be deleted.");
        }

        File.Delete(full);
        await GetFontsAsync(refresh: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The configured fonts, falling back to the best available ones.</summary>
    public async Task<FontChoices> GetChoicesAsync(CancellationToken cancellationToken = default)
    {
        var fonts = await GetFontsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var configured = _settings.Current.Fonts;
        return Resolve(fonts.Select(f => f.Info).ToList(), configured);
    }

    /// <summary>Picks fonts: the configured ones when they still exist, otherwise automatic picks.</summary>
    public static FontChoices Resolve(IReadOnlyList<FontFileInfo> fonts, FontSettings configured)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        ArgumentNullException.ThrowIfNull(configured);
        FontChoice? Valid(FontChoice? choice) => choice is not null && File.Exists(choice.Path) ? choice : null;

        var jaSans = Valid(configured.JapaneseSans) ?? Pick(fonts.Where(f => f.SupportsJapanese && !f.IsSerif), "JP");
        var jaSerif = Valid(configured.JapaneseSerif) ?? Pick(fonts.Where(f => f.SupportsJapanese && f.IsSerif), "JP") ?? jaSans;
        var chinese = Valid(configured.Chinese) ?? Pick(fonts.Where(f => f.SupportsChinese && !f.IsSerif), "SC");
        return new FontChoices(jaSans, jaSerif, chinese);
    }

    /// <summary>The face of a font for a region (<c>JP</c>, <c>SC</c>, <c>TC</c>) in pan-CJK collections.</summary>
    public static FontChoice ChoiceFor(FontFileInfo font, string region)
    {
        ArgumentNullException.ThrowIfNull(font);
        var face = font.Faces.FirstOrDefault(f => HasToken(f.Family, region)) ?? font.Faces[0];
        return new FontChoice(font.Path, face.Family);
    }

    private static FontChoice? Pick(IEnumerable<FontFileInfo> fonts, string region) =>
        fonts
            .OrderBy(f => f.Faces.Any(x => HasToken(x.Family, region)) ? 0 : 1)
            .ThenBy(f => WeightWords.Any(w => f.Family.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 0)
            .ThenBy(f => f.Family.Contains("Mono", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(f => f.Family.Length)
            .ThenBy(f => f.Size)
            .Select(f => ChoiceFor(f, region))
            .FirstOrDefault();

    private static bool HasToken(string family, string token) =>
        family.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(token, StringComparer.Ordinal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Found {Count} CJK fonts")]
    private partial void LogScanned(int count);
}
