using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Vintner.Core.Diagnostics;

/// <summary>
/// Masks credentials in log text (docs/02-architecture.md §6.2): the user's stored secrets
/// wherever they appear, and values of token/key/password-like fields, Bearer tokens and
/// credential query parameters.
/// </summary>
public static partial class SecretRedactor
{
    public const string Mask = "********";

    /// <summary>Shorter values are too likely to match ordinary text.</summary>
    private const int MinimumSecretLength = 6;

    private static readonly ConcurrentDictionary<string, byte> Secrets = new(StringComparer.Ordinal);

    /// <summary>Remembers a secret so it is masked wherever it appears.</summary>
    public static void Register(string? secret)
    {
        if (secret is { Length: >= MinimumSecretLength })
        {
            Secrets.TryAdd(secret.Trim(), 0);
        }
    }

    public static string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return text;
        }

        foreach (var secret in Secrets.Keys)
        {
            if (text.Contains(secret, StringComparison.Ordinal))
            {
                text = text.Replace(secret, Mask, StringComparison.Ordinal);
            }
        }

        text = Bearer().Replace(text, m => m.Groups[1].Value + Mask);
        text = Field().Replace(text, m => m.Groups[3].Value == Mask ? m.Value : m.Groups[1].Value + m.Groups[2].Value + Mask);
        return text;
    }

    /// <summary>For tests.</summary>
    internal static void Clear() => Secrets.Clear();

    [GeneratedRegex(@"(?i)\b(Bearer\s+)[A-Za-z0-9._~+/=-]{8,}")]
    private static partial Regex Bearer();

    /// <summary><c>token=…</c>, <c>"api_key": "…"</c>, <c>?access_token=…</c>, <c>PASSWORD: …</c>.</summary>
    [GeneratedRegex(@"(?i)((?:[a-z0-9_]*(?:token|secret|password|passwd|api[_-]?key|apikey|client_secret)[a-z0-9_]*)""?)(\s*[=:]\s*""?)([^\s""&,;'}\]]+)")]
    private static partial Regex Field();
}
