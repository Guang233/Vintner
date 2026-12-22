using System.IO.Compression;
using System.Text;
using Vintner.Core.Installation;
using Vintner.Infrastructure.Installation;

namespace Vintner.Infrastructure.Tests.Installation;

public sealed class GameArchiveTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly GameArchiveService _archives = new(new DiscImageService());

    static GameArchiveTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    private string Zip(string name, Encoding names, params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(_temp.Path, name);
        using (var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create, leaveOpen: false, names))
        {
            foreach (var (entryPath, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entryPath).Open());
                writer.Write(content);
            }
        }

        return path;
    }

    [Fact]
    public async Task Shift_jis_names_are_detected_and_extracted()
    {
        var zip = Zip("sakura.zip", Encoding.GetEncoding(932),
            ("サクラノ詩/サクラノ詩.exe", "MZ"), ("サクラノ詩/環境設定.exe", "MZ"), ("サクラノ詩/data/ボイス.xp3", "data"));

        Assert.True(_archives.IsArchive(zip));
        var inspection = await _archives.InspectAsync(zip, cancellationToken: Ct);
        Assert.Equal(FileNameEncoding.ShiftJis, inspection.Encodings[0].Name);
        Assert.True(inspection.HasCodePageNames);
        Assert.Equal(3, inspection.FileCount);
        Assert.False(inspection.NeedsPassword);
        Assert.Equal("サクラノ詩", Encoding.GetEncoding(932).GetString(Encoding.Latin1.GetBytes(inspection.RootDirectory!)));

        var destination = Path.Combine(_temp.Path, "out");
        var progress = new List<double>();
        await _archives.ExtractAsync(zip, destination, inspection.Encodings[0].Name, null, new Progress<double>(progress.Add), Ct);

        Assert.True(File.Exists(Path.Combine(destination, "サクラノ詩", "環境設定.exe")));
        Assert.Equal("data", await File.ReadAllTextAsync(Path.Combine(destination, "サクラノ詩", "data", "ボイス.xp3"), Ct));
    }

    [Fact]
    public async Task Gbk_and_utf8_names_are_detected()
    {
        var gbk = await _archives.InspectAsync(Zip("gbk.zip", Encoding.GetEncoding(936), ("樱之诗/简体中文补丁.exe", "MZ"), ("樱之诗/游戏说明.txt", "x")), cancellationToken: Ct);
        Assert.Equal(FileNameEncoding.Gbk, gbk.Encodings[0].Name);

        var utf8 = await _archives.InspectAsync(Zip("utf8.zip", Encoding.UTF8, ("ゲーム/起動.exe", "MZ")), cancellationToken: Ct);
        Assert.False(utf8.HasCodePageNames);
    }

    [Fact]
    public async Task Entries_escaping_the_destination_are_rejected()
    {
        var zip = Zip("evil.zip", Encoding.UTF8, ("../evil.txt", "x"));

        await Assert.ThrowsAsync<InvalidDataException>(() => _archives.ExtractAsync(zip, Path.Combine(_temp.Path, "out"), FileNameEncoding.Utf8, null, null, Ct));
        Assert.False(File.Exists(Path.Combine(_temp.Path, "evil.txt")));
    }

    [Fact]
    public async Task Non_archives_are_reported()
    {
        var file = Path.Combine(_temp.Path, "game.exe");
        await File.WriteAllTextAsync(file, "MZ not an archive", Ct);
        Assert.False(_archives.IsArchive(file));

        var broken = Path.Combine(_temp.Path, "broken.zip");
        await File.WriteAllTextAsync(broken, "garbage", Ct);
        await Assert.ThrowsAsync<InvalidDataException>(() => _archives.InspectAsync(broken, cancellationToken: Ct));
    }
}
