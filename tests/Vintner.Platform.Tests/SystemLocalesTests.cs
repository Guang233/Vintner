using Vintner.Platform.Linux.Locales;

namespace Vintner.Platform.Tests;

public class SystemLocalesTests
{
    [Theory]
    [InlineData("ja_JP.UTF-8", "ja_jp.utf8")]
    [InlineData("zh_CN.utf8", "zh_cn.utf8")]
    [InlineData(" C.UTF-8 ", "c.utf8")]
    public void Normalizes_names(string locale, string expected)
    {
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(expected, SystemLocales.Normalize(locale));
        }
    }

    [Fact]
    public void Reads_the_installed_locales()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var locales = new SystemLocales();
        Assert.True(locales.IsAvailable("C.UTF-8"));
        Assert.True(locales.IsAvailable("POSIX"));
        Assert.False(locales.IsAvailable("xx_YY.UTF-8"));
    }
}
