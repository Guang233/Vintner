namespace Vintner.Core.Settings;

public interface ISettingsService
{
    /// <summary>The current settings snapshot.</summary>
    AppSettings Current { get; }

    /// <summary>Raised after settings were changed and persisted. Argument is the new snapshot.</summary>
    event EventHandler<AppSettings>? Changed;

    /// <summary>Loads settings from disk. Corrupt files are preserved and replaced by defaults.</summary>
    Task LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies <paramref name="update"/> to the current settings and persists the result.</summary>
    Task UpdateAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default);
}
