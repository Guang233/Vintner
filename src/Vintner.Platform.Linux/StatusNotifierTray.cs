using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Tmds.DBus.Protocol;
using Vintner.Core.Platform;

namespace Vintner.Platform.Linux;

/// <summary>
/// Follows the desktop's tray (StatusNotifierItem): there is one while some program owns
/// <c>org.kde.StatusNotifierWatcher</c> on the session bus. KDE Plasma, most panels (waybar and
/// other Wayland shells, XFCE, Cinnamon) provide it; GNOME needs the AppIndicator extension.
/// Avalonia's tray icon registers with the same watcher, so this is exactly when it shows.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed partial class StatusNotifierTray(ILogger<StatusNotifierTray> logger) : ITrayHost, IDisposable
{
    internal const string WatcherName = "org.kde.StatusNotifierWatcher";

    private readonly CancellationTokenSource _stop = new();
    private DBusConnection? _connection;
    private volatile bool _available;

    public bool IsAvailable => _available;

    public event EventHandler? AvailabilityChanged;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_connection is not null)
        {
            return;
        }

        if (DBusAddress.Session is not { } address)
        {
            LogNoSessionBus();
            return;
        }

        try
        {
            _connection = new DBusConnection(address);
            await _connection.ConnectAsync().ConfigureAwait(false);
            var watcher = await _connection.WatchNameOwnerAsync(WatcherName).ConfigureAwait(false);
            Update(watcher.GetCurrentOwner());
            _ = FollowAsync(watcher);
        }
        catch (Exception ex) when (ex is DBusConnectionException or DBusExceptionBase or IOException or InvalidOperationException)
        {
            LogUnavailable(ex);
        }
    }

    private async Task FollowAsync(NameOwnerWatcher watcher)
    {
        using (watcher)
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    try
                    {
                        if (watcher.GetCurrentOwner() is { } owner)
                        {
                            using var changed = CancellationTokenSource.CreateLinkedTokenSource(watcher.GetOwnerChangedCancellationToken(owner), _stop.Token);
                            await Task.Delay(Timeout.Infinite, changed.Token).ConfigureAwait(false);
                        }
                        else
                        {
                            await watcher.WaitForOwnerAsync(_stop.Token).ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
                    {
                        // The owner changed.
                    }

                    Update(watcher.GetCurrentOwner());
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }
            catch (Exception ex) when (ex is DBusConnectionException or DBusExceptionBase or IOException or InvalidOperationException)
            {
                LogLost(ex);
                Update(null);
            }
        }
    }

    private void Update(string? owner)
    {
        var available = owner is not null;
        if (available == _available)
        {
            return;
        }

        _available = available;
        LogAvailability(available, owner ?? "-");
        AvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _connection?.Dispose();
        _stop.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tray (StatusNotifierWatcher) available: {Available} (owner {Owner})")]
    private partial void LogAvailability(bool available, string owner);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No D-Bus session bus (DBUS_SESSION_BUS_ADDRESS is not set): no tray icon, closing the window quits")]
    private partial void LogNoSessionBus();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not watch the tray on the session bus: no tray icon, closing the window quits")]
    private partial void LogUnavailable(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lost the session bus while following the tray")]
    private partial void LogLost(Exception exception);
}
