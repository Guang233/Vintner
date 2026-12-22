using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Vintner.Core.Net;
using Vintner.Core.Settings;

namespace Vintner.Infrastructure.Net;

/// <summary>The application's shared <see cref="HttpClient"/>, going through the user's proxy.</summary>
public sealed partial class VintnerHttp : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly ILogger<VintnerHttp> _logger;
    private string? _described;

    public VintnerHttp(ISettingsService settings, ILogger<VintnerHttp> logger)
    {
        _settings = settings;
        _logger = logger;
        Client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            Proxy = new SettingsProxy(settings),
            UseProxy = true,
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        // A generic client name; never include personal data here.
        Client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Vintner", "0.1"));
        Describe(settings.Current);
        settings.Changed += OnSettingsChanged;
    }

    public HttpClient Client { get; }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        Client.Dispose();
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => Describe(settings);

    /// <summary>Failed downloads are often about the proxy, so the log says which one is used.</summary>
    private void Describe(AppSettings settings)
    {
        var network = settings.Network;
        var description = NetworkProxy.CustomAddress(network) is { } address ? address.ToString() : network.Proxy.ToString();
        if (Interlocked.Exchange(ref _described, description) != description)
        {
            LogProxy(description);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Network proxy: {Proxy}")]
    private partial void LogProxy(string proxy);

    /// <summary>Asked for every request, so a change applies at once.</summary>
    private sealed class SettingsProxy(ISettingsService settings) : IWebProxy, ICredentials
    {
        // The handler reads this once; who asks for what is decided in GetCredential.
        public ICredentials? Credentials
        {
            get => this;
            set => throw new NotSupportedException();
        }

        public Uri? GetProxy(Uri destination) => settings.Current.Network switch
        {
            { Proxy: ProxyMode.None } => null,
            { Proxy: ProxyMode.Custom } network when NetworkProxy.CustomAddress(network) is { } address => destination.IsLoopback ? null : address,
            _ => HttpClient.DefaultProxy.IsBypassed(destination) ? null : HttpClient.DefaultProxy.GetProxy(destination),
        };

        public bool IsBypassed(Uri host) => GetProxy(host) is null;

        /// <summary>The system's proxy may ask for a password (<c>http://user:password@…</c>).</summary>
        public NetworkCredential? GetCredential(Uri uri, string authType) =>
            settings.Current.Network.Proxy == ProxyMode.None || NetworkProxy.CustomAddress(settings.Current.Network) is not null
                ? null
                : HttpClient.DefaultProxy.Credentials?.GetCredential(uri, authType);
    }
}
