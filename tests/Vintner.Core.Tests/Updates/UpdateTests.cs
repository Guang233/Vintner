using Vintner.Core.Net;
using Vintner.Core.Updates;

namespace Vintner.Core.Tests.Updates;

public class UpdateTests
{
    private static ReleaseInfo Release(string tag, bool test = false) => new() { Tag = tag, IsPrerelease = test };

    [Theory]
    [InlineData("0.1.1", "v0.1.2")]
    [InlineData("0.9.0", "0.10.0")]
    [InlineData("0.2.0-beta.9", "v0.2.0-beta.10")]
    [InlineData("0.2.0-beta.1", "0.2.0")]
    [InlineData("0.2.0-alpha", "0.2.0-beta")]
    [InlineData("0.2", "0.2.1")]
    public void Versions_are_ordered(string older, string newer)
    {
        Assert.True(AppVersion.TryParse(older, out var a) && AppVersion.TryParse(newer, out var b) && a.CompareTo(b) < 0 && b.CompareTo(a) > 0);
        Assert.True(AppVersion.TryParse(older + "+1c82e63", out var built) && built.CompareTo(a) == 0);
    }

    [Fact]
    public void Test_releases_are_offered_while_there_is_nothing_else_or_to_those_who_run_one()
    {
        ReleaseInfo[] tests = [Release("v0.1.2", test: true), Release("v0.1.1", test: true)];
        Assert.Equal("v0.1.2", UpdateService.Newest(tests, "0.1.1+abc")?.Tag);
        Assert.Null(UpdateService.Newest(tests, "0.1.2"));
        Assert.Null(UpdateService.Newest(tests, "unknown"));
        Assert.Null(UpdateService.Newest([], "0.1.1"));

        ReleaseInfo[] mixed = [Release("v1.1.0", test: true), Release("v1.0.0"), Release("v0.9.0", test: true), Release("nightly")];
        Assert.Null(UpdateService.Newest(mixed, "1.0.0"));
        Assert.Equal("v1.1.0", UpdateService.Newest(mixed, "0.9.0")?.Tag);
        Assert.Equal("v1.0.0", UpdateService.Newest(mixed, "0.8.0")?.Tag);
    }

    [Fact]
    public void Notes_become_text_in_the_users_language()
    {
        const string notes = """
            Adds **packages** for `Debian`.

            ## Downloads

            | System | File |
            |---|---|
            | Windows | `setup.exe` |

            ## Good to know

            - See the [issues](https://example.invalid/x).

            ---

            ## 中文说明

            新增了 Debian 安装包。

            - 直接安装即可
            """;
        Assert.Equal("Adds packages for Debian.\n\nGood to know\n\n• See the issues.", ReleaseNotes.ToText(notes, "en"));
        Assert.Equal("新增了 Debian 安装包。\n\n• 直接安装即可", ReleaseNotes.ToText(notes, "zh-Hans"));
        Assert.StartsWith("Adds", ReleaseNotes.ToText(notes, "ja"), StringComparison.Ordinal);
        Assert.Equal("", ReleaseNotes.ToText(null, "en"));
    }
}
