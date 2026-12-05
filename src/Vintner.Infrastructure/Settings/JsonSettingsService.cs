using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Vintner.Core.Platform;
using Vintner.Core.Settings;

namespace Vintner.Infrastructure.Settings;

/// <summary>
/// Stores <see cref="AppSettings"/> as JSON in the config directory. Writes are atomic
/// (temp file + rename); a corrupt file is kept aside and replaced by defaults.
/// </summary>
public sealed partial class JsonSettingsService : ISettingsService, IDisposable
{
    internal static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly string _path;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<JsonSettingsService> _logger;

    public JsonSettingsService(IAppPaths paths, TimeProvider timeProvider, ILogger<JsonSettingsService> logger)
    {
        _path = paths.SettingsPath;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public AppSettings Current { get; private set; } = new();

    public event EventHandler<AppSettings>? Changed;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path))
        {
            Current = new AppSettings();
            return;
        }

        try
        {
            await using var stream = File.OpenRead(_path);
            var loaded = await JsonSerializer.DeserializeAsync<AppSettings>(stream, SerializerOptions, cancellationToken)
                         ?? new AppSettings();
            Current = Upgrade(loaded);
        }
        catch (JsonException ex)
        {
            var aside = $"{_path}.corrupt-{_timeProvider.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}";
            File.Move(_path, aside, overwrite: true);
            LogCorrupt(ex, aside);
            Current = new AppSettings();
        }
    }

    public async Task UpdateAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        AppSettings updated;
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            updated = update(Current);
            if (updated == Current)
            {
                return;
            }

            await WriteAsync(updated, cancellationToken).ConfigureAwait(false);
            Current = updated;
        }
        finally
        {
            _writeLock.Release();
        }

        Changed?.Invoke(this, updated);
    }

    public void Dispose() => _writeLock.Dispose();

    private static AppSettings Upgrade(AppSettings settings)
    {
        // No schema migrations yet. Future versions transform older snapshots here.
        return settings.SchemaVersion == AppSettings.CurrentSchemaVersion
            ? settings
            : settings with { SchemaVersion = AppSettings.CurrentSchemaVersion };
    }

    private async Task WriteAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, settings, SerializerOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, _path, overwrite: true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Settings file was corrupt and has been moved to {Path}; using defaults")]
    private partial void LogCorrupt(Exception exception, string path);
}
