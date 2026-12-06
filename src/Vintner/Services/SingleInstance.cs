using System.IO.Pipes;
using Serilog;
using Vintner.Core.Platform;

namespace Vintner.Services;

/// <summary>
/// One Vintner per user and data directory (FR-LIB-10): later starts forward their command line
/// to the running instance over a local pipe (a Unix socket on Linux) and exit.
/// </summary>
public sealed class SingleInstance(string channel, Func<AppCommand, Task> handler) : IDisposable
{
    private const string Ack = "ok";

    private readonly CancellationTokenSource _stop = new();

    /// <summary>Sends <paramref name="command"/> to a running instance.</summary>
    /// <returns>False when no instance answered.</returns>
    public static bool TryForward(string channel, AppCommand command, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            using var client = new NamedPipeClientStream(".", channel, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            client.Connect((int)timeout.TotalMilliseconds);
            using var reader = new StreamReader(client);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(command.Serialize());
            return reader.ReadLine() == Ack;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Listens for forwarded commands until disposed.</summary>
    public void Start() => _ = Task.Run(ListenAsync);

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    channel, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                using var reader = new StreamReader(server);
                await using var writer = new StreamWriter(server) { AutoFlush = true };
                var command = AppCommand.Deserialize(await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false));
                await writer.WriteLineAsync(Ack).ConfigureAwait(false);
                if (command is not null)
                {
                    Log.Information("Command from another instance: {Command}", command);
                    await handler(command).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (IOException ex)
            {
                Log.Warning(ex, "Single-instance channel error");
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
