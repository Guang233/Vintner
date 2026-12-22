using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Net;
using Vintner.Core.Processes;
using Vintner.Core.Settings;
using Vintner.Infrastructure.Net;
using Vintner.Infrastructure.Settings;

namespace Vintner.Infrastructure.Tests.Net;

/// <summary>Vintner's requests and tools go through the user's proxy (FR-GEN-04).</summary>
public sealed class ProxyTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("127.0.0.1:7890", "http://127.0.0.1:7890/")]
    [InlineData(" http://proxy.lan:8080/ ", "http://proxy.lan:8080/")]
    [InlineData("socks5://127.0.0.1:1080", "socks5://127.0.0.1:1080")]
    [InlineData("socks5h://127.0.0.1:1080", "socks5://127.0.0.1:1080")]
    [InlineData("[::1]:7890", "http://[::1]:7890/")]
    [InlineData("proxy.lan:80", "http://proxy.lan:80/")]
    [InlineData("", null)]
    [InlineData("127.0.0.1", null)]
    [InlineData("http://proxy.lan", null)]
    [InlineData("socks5://127.0.0.1", null)]
    [InlineData("ftp://127.0.0.1:21", null)]
    [InlineData("http://me:secret@127.0.0.1:7890", null)]
    [InlineData("http://127.0.0.1:7890/path", null)]
    [InlineData("not a proxy", null)]
    public void Addresses_are_read(string text, string? expected)
    {
        Assert.Equal(expected is not null, NetworkProxy.TryParse(text, out var address));
        Assert.Equal(expected is null ? null : new Uri(expected), address);
    }

    [Fact]
    public void Tools_get_the_proxy_in_their_environment()
    {
        var spec = new ProcessSpec { Command = ["winetricks"], EnvironmentSet = new Dictionary<string, string> { ["WINEPREFIX"] = "/p" } };

        Assert.Same(spec, NetworkProxy.Apply(spec, new NetworkSettings()));

        var custom = NetworkProxy.Apply(spec, new NetworkSettings { Proxy = ProxyMode.Custom, ProxyAddress = "socks5://127.0.0.1:1080" });
        Assert.Equal("socks5h://127.0.0.1:1080", custom.EnvironmentSet["https_proxy"]);
        Assert.Equal("/p", custom.EnvironmentSet["WINEPREFIX"]);

        var none = NetworkProxy.Apply(spec, new NetworkSettings { Proxy = ProxyMode.None });
        Assert.Contains("https_proxy", none.EnvironmentRemove);
    }

    [Fact]
    public async Task Requests_go_through_the_proxy_as_soon_as_it_is_set()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var settings = new JsonSettingsService(_temp.Paths, TimeProvider.System, NullLogger<JsonSettingsService>.Instance);
        using var http = new VintnerHttp(settings, NullLogger<VintnerHttp>.Instance);
        await settings.UpdateAsync(
            s => s with { Network = s.Network with { Proxy = ProxyMode.Custom, ProxyAddress = listener.LocalEndpoint.ToString() } }, Ct);

        var answer = http.Client.GetStringAsync(new Uri("http://vintner.invalid/hello"), Ct);
        using var client = await listener.AcceptTcpClientAsync(Ct);
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var request = await reader.ReadLineAsync(Ct);
        while (await reader.ReadLineAsync(Ct) is { Length: > 0 })
        {
        }

        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nhi"u8.ToArray(), Ct);

        Assert.Equal("hi", await answer);
        Assert.Equal("GET http://vintner.invalid/hello HTTP/1.1", request);
    }
}
