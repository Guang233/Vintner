using System.IO.Compression;
using Vintner.Core.Diagnostics;
using Vintner.Core.Platform;

namespace Vintner.Core.Tests.Diagnostics;

[Collection(nameof(SecretRedactor))]
public sealed class SecretRedactorTests : IDisposable
{
    public SecretRedactorTests() => SecretRedactor.Clear();

    public void Dispose() => SecretRedactor.Clear();

    [Theory]
    [InlineData("GET https://api.example/x?access_token=abc123secret&page=2", "GET https://api.example/x?access_token=********&page=2")]
    [InlineData("{\"api_key\": \"sk-live-0123456789\"}", "{\"api_key\": \"********\"}")]
    [InlineData("Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig", "Authorization: Bearer ********")]
    [InlineData("PASSWORD=hunter22 next", "PASSWORD=******** next")]
    [InlineData("GITHUB_TOKEN: ghp_abcdefghijklmnop", "GITHUB_TOKEN: ********")]
    [InlineData("Launched game 42 with gamemoderun %command%", "Launched game 42 with gamemoderun %command%")]
    [InlineData("The tokenizer works; key mapping ok", "The tokenizer works; key mapping ok")]
    public void Masks_credential_fields(string input, string expected) => Assert.Equal(expected, SecretRedactor.Redact(input));

    [Fact]
    public void Masks_registered_secrets_anywhere()
    {
        SecretRedactor.Register("0f3c9a7b2e");
        SecretRedactor.Register("abc");

        Assert.Equal("url=https://x/0f3c%20 ******** done abc", SecretRedactor.Redact("url=https://x/0f3c%20 0f3c9a7b2e done abc"));
    }
}

[Collection(nameof(SecretRedactor))]
public sealed class DiagnosticsBundleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vintner-diag-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SecretRedactor.Clear();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Bundle_contains_system_settings_and_recent_logs_with_secrets_masked()
    {
        var ct = TestContext.Current.CancellationToken;
        IAppPaths paths = new AppPaths(Path.Combine(_root, "config"), Path.Combine(_root, "data"), Path.Combine(_root, "cache"), Path.Combine(_root, "state"));
        paths.EnsureCreated();
        SecretRedactor.Register("sgdb-key-123456");
        await File.WriteAllTextAsync(paths.SettingsPath, "{\"language\":\"zh-Hans\"}", ct);
        Directory.CreateDirectory(paths.LogsDirectory);
        var today = Path.Combine(paths.LogsDirectory, "vintner-20261206.log");
        await File.WriteAllTextAsync(today, "2026-12-06 10:00:00.000 +08:00 [INF] X: key sgdb-key-123456 used\n", ct);
        var old = Path.Combine(paths.LogsDirectory, "vintner-20261101.log");
        await File.WriteAllTextAsync(old, "old", ct);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        var game = Path.Combine(paths.LogsDirectory, "games", Guid.NewGuid().ToString());
        Directory.CreateDirectory(game);
        await File.WriteAllTextAsync(Path.Combine(game, "20261206-100000.log"), "launch", ct);

        // The current log is open for writing while exporting.
        await using (new FileStream(today, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            await DiagnosticsBundle.CreateAsync(paths, Path.Combine(_root, "out.zip"), DateTimeOffset.UtcNow, ct);
        }

        await using var zip = await ZipFile.OpenReadAsync(Path.Combine(_root, "out.zip"), ct);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("system.txt", names);
        Assert.Contains("settings.json", names);
        Assert.Contains("logs/vintner-20261206.log", names);
        Assert.DoesNotContain("logs/vintner-20261101.log", names);
        Assert.Contains(names, n => n.StartsWith("logs/games/", StringComparison.Ordinal));
        using var reader = new StreamReader(await zip.GetEntry("logs/vintner-20261206.log")!.OpenAsync(ct));
        var text = await reader.ReadToEndAsync(ct);
        Assert.DoesNotContain("sgdb-key-123456", text, StringComparison.Ordinal);
        Assert.Contains(SecretRedactor.Mask, text, StringComparison.Ordinal);
        using var system = new StreamReader(await zip.GetEntry("system.txt")!.OpenAsync(ct));
        Assert.Contains(".NET", await system.ReadToEndAsync(ct), StringComparison.Ordinal);
    }
}
