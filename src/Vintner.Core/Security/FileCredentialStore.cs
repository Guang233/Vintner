using System.Text;
using System.Text.Json;
using Vintner.Core.Metadata;
using Vintner.Core.Platform;

namespace Vintner.Core.Security;

/// <summary>
/// Secrets in <c>&lt;config&gt;/credentials.json</c>, readable only by the user. Values can be
/// transformed (e.g. DPAPI on Windows); the default keeps them as-is, protected by file permissions.
/// </summary>
public class FileCredentialStore : ICredentialStore
{
    private readonly Lock _gate = new();
    private Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public FileCredentialStore(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        FilePath = Path.Combine(paths.ConfigDirectory, "credentials.json");
    }

    public string FilePath { get; }

    public virtual string Backend => FilePath;

    public string? GetValue(string name)
    {
        lock (_gate)
        {
            return _values.GetValueOrDefault(name);
        }
    }

    public virtual async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(
                await File.ReadAllTextAsync(FilePath, cancellationToken).ConfigureAwait(false)) ?? [];
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in stored)
            {
                if (Unprotect(value) is { } plain)
                {
                    values[name] = plain;
                }
            }

            lock (_gate)
            {
                _values = values;
            }
        }
        catch (JsonException)
        {
            // A damaged file must not prevent startup; the user can enter the keys again.
        }
    }

    public virtual async Task SetAsync(string name, string? value, CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> snapshot;
        lock (_gate)
        {
            if (string.IsNullOrEmpty(value))
            {
                _values.Remove(name);
            }
            else
            {
                _values[name] = value;
            }

            snapshot = new Dictionary<string, string>(_values, StringComparer.Ordinal);
        }

        await WriteAsync(snapshot, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates the in-memory value only (for stores that keep secrets elsewhere).</summary>
    protected void SetCached(string name, string? value)
    {
        lock (_gate)
        {
            if (string.IsNullOrEmpty(value))
            {
                _values.Remove(name);
            }
            else
            {
                _values[name] = value;
            }
        }
    }

    protected virtual string Protect(string value) => value;

    protected virtual string? Unprotect(string value) => value;

    private async Task WriteAsync(Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        var json = JsonSerializer.Serialize(values.ToDictionary(kv => kv.Key, kv => Protect(kv.Value)));

        // Create with user-only permissions before writing any secret.
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            await stream.WriteAsync(Encoding.UTF8.GetBytes(json), cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, FilePath, overwrite: true);
    }
}
