namespace Vintner.Core.Platform;

/// <summary>
/// Whether the desktop can show Vintner's tray icon (docs/06-ui-design.md §4.11). Closing the
/// window only keeps Vintner running in the background while it can: otherwise there would be no
/// way back to it but starting it again.
/// </summary>
public interface ITrayHost
{
    /// <summary>The desktop shows tray icons right now.</summary>
    bool IsAvailable { get; }

    /// <summary>Raised, on any thread, when <see cref="IsAvailable"/> changes (a panel restarted, an extension was turned on).</summary>
    event EventHandler? AvailabilityChanged;

    /// <summary>Finds out whether a tray is there and starts following it.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);
}

/// <summary>A desktop whose shell always has a tray (the Windows notification area).</summary>
public sealed class FixedTrayHost(bool isAvailable = true) : ITrayHost
{
    public bool IsAvailable { get; private set; } = isAvailable;

    public event EventHandler? AvailabilityChanged;

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Changes the availability (tests use it to take the tray away).</summary>
    public void Set(bool isAvailable)
    {
        if (IsAvailable != isAvailable)
        {
            IsAvailable = isAvailable;
            AvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
