using System.Diagnostics;
using System.Runtime.Versioning;
using Vintner.Core.Metadata;
using Vintner.Core.Platform;
using Vintner.Core.Processes;
using Vintner.Core.Security;

namespace Vintner.Platform.Linux.Security;

/// <summary>
/// Stores secrets in the desktop keyring (Secret Service: GNOME Keyring, KWallet, KeePassXC)
/// through <c>secret-tool</c>. Falls back to the user-only credentials file when the tool or
/// a keyring is unavailable.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class SecretServiceCredentialStore(IAppPaths paths) : FileCredentialStore(paths)
{
    private static readonly string[] KnownNames = [CredentialNames.GitHubToken, CredentialNames.SteamGridDbKey, CredentialNames.BangumiToken];

    private readonly string? _secretTool = ExecutableLocator.FindInPath("secret-tool");
    private bool _keyringWorks;

    public override string Backend => _keyringWorks ? "Secret Service (secret-tool)" : base.Backend;

    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await base.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (_secretTool is null)
        {
            return;
        }

        foreach (var name in KnownNames)
        {
            var (code, output) = await RunAsync(["lookup", "application", "vintner", "key", name], null, cancellationToken).ConfigureAwait(false);
            if (code == 0)
            {
                _keyringWorks = true;
                SetCached(name, output.TrimEnd('\n'));
            }
            else if (code == 1)
            {
                // Not found, but the keyring answered.
                _keyringWorks = true;
            }
        }
    }

    public override async Task SetAsync(string name, string? value, CancellationToken cancellationToken = default)
    {
        if (_secretTool is not null)
        {
            var (code, _) = string.IsNullOrEmpty(value)
                ? await RunAsync(["clear", "application", "vintner", "key", name], null, cancellationToken).ConfigureAwait(false)
                : await RunAsync(["store", "--label=Vintner: " + name, "application", "vintner", "key", name], value, cancellationToken).ConfigureAwait(false);
            if (code == 0)
            {
                _keyringWorks = true;
                SetCached(name, value);

                // Remove any copy left in the fallback file.
                if (base.GetValue(name) is not null || File.Exists(FilePath))
                {
                    await base.SetAsync(name, null, cancellationToken).ConfigureAwait(false);
                }

                SetCached(name, value);
                return;
            }
        }

        await base.SetAsync(name, value, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(int Code, string Output)> RunAsync(IReadOnlyList<string> args, string? input, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(_secretTool!)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        try
        {
            using var process = Process.Start(start)!;
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input).ConfigureAwait(false);
            }

            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            _ = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A locked keyring may wait for a password prompt; give up and use the file.
                process.Kill();
                return (-1, string.Empty);
            }

            return (process.ExitCode, await output.ConfigureAwait(false));
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, string.Empty);
        }
    }
}
