using System.Text;
using DiscUtils.Iso9660;
using Vintner.Core.Installation;
using Vintner.Infrastructure.Installation;

namespace Vintner.Infrastructure.Tests.Installation;

public sealed class DiscImageTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly DiscImageService _discs = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    internal static void Build(string path, string label, params (string Path, string Content)[] files)
    {
        var builder = new CDBuilder { UseJoliet = true, VolumeIdentifier = label };
        foreach (var (name, content) in files)
        {
            builder.AddFile(name.Replace('/', '\\'), Encoding.UTF8.GetBytes(content));
        }

        builder.Build(path);
    }

    /// <summary>The same disc as raw sectors, as mdf and bin images of CDs store it.</summary>
    private static void ToRaw(string iso, string raw, int sector, int header)
    {
        using var input = File.OpenRead(iso);
        using var output = File.Create(raw);
        var data = new byte[2048];
        while (input.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) == data.Length)
        {
            var full = new byte[sector];
            data.CopyTo(full, header);
            output.Write(full);
        }
    }

    [Theory]
    [InlineData("game.iso", 2048, 0)]
    [InlineData("game.mdf", 2352, 16)]
    [InlineData("game.bin", 2352, 24)]
    [InlineData("game.img", 2448, 16)]
    public async Task Discs_are_read_in_every_sector_layout(string name, int sector, int header)
    {
        var large = new string('x', 5000) + "end";
        var iso = Path.Combine(_temp.Path, "source.iso");
        Build(iso, "SAKURA_1", ("setup.exe", "MZ"), ("autorun.inf", "[autorun]\r\nopen=menu.exe /run\r\n"), ("menu.exe", "MZ"), ("データ/背景.xp3", large));
        var image = Path.Combine(_temp.Path, name);
        ToRaw(iso, image, sector, header);

        Assert.True(_discs.IsDiscImage(image));
        var disc = await _discs.InspectAsync(image, Ct);
        Assert.Equal("SAKURA_1", disc.Label);
        Assert.Contains("データ/背景.xp3", disc.Files);
        Assert.Equal(["setup.exe", "menu.exe"], disc.Installers);

        var target = Path.Combine(_temp.Path, "out");
        await _discs.ExtractAsync(image, target, null, Ct);
        Assert.Equal(large, await File.ReadAllTextAsync(Path.Combine(target, "データ", "背景.xp3"), Ct));
    }

    [Fact]
    public async Task The_cue_and_mds_files_lead_to_the_image()
    {
        Build(Path.Combine(_temp.Path, "a.bin"), "A", ("game.exe", "MZ"));
        var cue = Path.Combine(_temp.Path, "a.cue");
        await File.WriteAllTextAsync(cue, "FILE \"a.bin\" BINARY", Ct);

        Assert.True(_discs.IsDiscImage(cue));
        Assert.Empty((await _discs.InspectAsync(cue, Ct)).Installers); // the game itself is on the disc
    }

    [Fact]
    public async Task Other_and_damaged_files_are_refused()
    {
        var data = Path.Combine(_temp.Path, "game.bin");
        await File.WriteAllBytesAsync(data, new byte[100_000], Ct);
        Assert.False(_discs.IsDiscImage(data));
        await Assert.ThrowsAsync<InvalidDataException>(() => _discs.InspectAsync(data, Ct));

        var cut = Path.Combine(_temp.Path, "cut.iso");
        Build(cut, "CUT", ("setup.exe", "MZ"), ("zz.dat", new string('x', 200_000)));
        await using (var file = File.OpenWrite(cut))
        {
            file.SetLength(file.Length - 150_000);
        }

        await Assert.ThrowsAnyAsync<IOException>(() => _discs.ExtractAsync(cut, Path.Combine(_temp.Path, "out"), null, Ct));
    }
}
