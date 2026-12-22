using System.Diagnostics.CodeAnalysis;
using Vintner.Core.Processes;
using Vintner.Core.Settings;

namespace Vintner.Core.Net;

public enum ProxyMode
{
    /// <summary>What the system says: the Windows proxy settings, or <c>http_proxy</c> and the like on Linux.</summary>
    System,
    None,
    Custom,
}

/// <summary>The user's proxy (FR-GEN-04), for Vintner's own requests and for the tools that download things.</summary>
public static class NetworkProxy
{
    private static readonly string[] Schemes = ["http", "https", "socks4", "socks4a", "socks5"];

    private static readonly string[] Variables = ["http_proxy", "https_proxy", "all_proxy", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY"];

    /// <summary>
    /// Reads <c>host:port</c> or <c>scheme://host:port</c>. User names and passwords are not
    /// accepted: the address is kept in the settings file as it is.
    /// </summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out Uri? address)
    {
        address = null;
        var value = text?.Trim().TrimEnd('/') ?? string.Empty;
        if (value.Length == 0)
        {
            return false;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "http://" + value;
        }

        // socks5h only says who resolves names; .NET always leaves that to the proxy.
        value = value.Replace("socks5h://", "socks5://", StringComparison.OrdinalIgnoreCase);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || !Schemes.Contains(uri.Scheme, StringComparer.Ordinal)
            || uri.Host.Length == 0 || uri.UserInfo.Length > 0
            || !value.EndsWith($":{uri.Port}", StringComparison.Ordinal) // a port left out is more likely forgotten than 80
            || uri.PathAndQuery.Trim('/').Length > 0)
        {
            return false;
        }

        address = uri;
        return true;
    }

    /// <summary>The proxy to use for everything, or null when the mode is another one or the address is unusable.</summary>
    public static Uri? CustomAddress(NetworkSettings settings) =>
        settings.Proxy == ProxyMode.Custom && TryParse(settings.ProxyAddress, out var address) ? address : null;

    /// <summary>Has a tool that downloads things (winetricks, umu) use the same way out.</summary>
    public static ProcessSpec Apply(ProcessSpec spec, NetworkSettings settings)
    {
        if (settings.Proxy == ProxyMode.None)
        {
            return spec with { EnvironmentRemove = [.. spec.EnvironmentRemove, .. Variables] };
        }

        if (CustomAddress(settings) is not { } address)
        {
            return spec;
        }

        // For curl and wget socks5h is the one that also leaves names to the proxy.
        var value = address.GetLeftPart(UriPartial.Authority).Replace("socks5://", "socks5h://", StringComparison.Ordinal);
        var environment = new Dictionary<string, string>(spec.EnvironmentSet);
        foreach (var variable in Variables)
        {
            environment[variable] = value;
        }

        environment["no_proxy"] = environment["NO_PROXY"] = "localhost,127.0.0.1,::1";
        return spec with { EnvironmentSet = environment };
    }
}
