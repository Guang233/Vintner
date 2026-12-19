using System.Text;
using Vintner.Core.Metadata;

namespace Vintner.Core.Tests.Metadata;

public class ImageFormatTests
{
    [Theory]
    [InlineData("FFD8FFE000104A464946", ".jpg")]
    [InlineData("89504E470D0A1A0A0000", ".png")]
    [InlineData("474946383961", ".gif")]
    [InlineData("524946462400000057454250565038", ".webp")]
    [InlineData("424D3E000000", ".bmp")]
    [InlineData("0000001C6674797061766966", ".avif")]
    [InlineData("3C68746D6C3E", null)]
    [InlineData("", null)]
    public void Tells_the_format_from_the_first_bytes(string hex, string? extension)
    {
        Assert.Equal(extension, ImageFormat.ExtensionOf(Convert.FromHexString(hex)));
    }

    [Fact]
    public void Reads_the_header_of_a_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vintner-image-{Guid.NewGuid():N}.jpg");
        try
        {
            File.WriteAllBytes(path, [.. Encoding.ASCII.GetBytes("RIFF"), 0, 0, 0, 0, .. Encoding.ASCII.GetBytes("WEBPVP8 ")]);
            Assert.Equal(".webp", ImageFormat.ExtensionOf(path));
            Assert.Null(ImageFormat.ExtensionOf(path + ".missing"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
