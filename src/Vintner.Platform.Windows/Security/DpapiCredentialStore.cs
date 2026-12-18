using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Vintner.Core.Platform;
using Vintner.Core.Security;

namespace Vintner.Platform.Windows.Security;

/// <summary>Secrets encrypted with DPAPI for the current Windows user.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiCredentialStore(IAppPaths paths) : FileCredentialStore(paths)
{
    private static readonly byte[] Entropy = "Vintner credentials"u8.ToArray();

    public override string Backend => $"DPAPI ({FilePath})";

    protected override string Protect(string value) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));

    protected override string? Unprotect(string value)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
