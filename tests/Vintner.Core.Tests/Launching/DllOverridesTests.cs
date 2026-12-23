using Vintner.Core.Launching;

namespace Vintner.Core.Tests.Launching;

public class DllOverridesTests
{
    [Fact]
    public void Reads_the_forms_wine_reads()
    {
        Assert.Equal(
            [
                new DllOverride("winmm", DllOverrideMode.NativeFirst),
                new DllOverride("d3d9", DllOverrideMode.BuiltinFirst),
                new DllOverride("*dxgi", DllOverrideMode.NativeOnly),
                new DllOverride("winemenubuilder.exe", DllOverrideMode.Disabled),
                new DllOverride("mshtml", DllOverrideMode.Disabled),
                new DllOverride("version", DllOverrideMode.BuiltinOnly),
            ],
            DllOverrides.Parse("version.dll,winmm=n,b; d3d9=builtin,native;*dxgi=native;winemenubuilder.exe=d;mshtml=;broken;version=b"));
        Assert.Empty(DllOverrides.Parse(null));
    }

    [Fact]
    public void Writes_what_it_reads_and_merges_without_undoing_other_dlls()
    {
        const string text = "version=n,b;d3d9=b,n;dxgi=n;winmm=b;mshtml=";
        Assert.Equal(text, DllOverrides.Format(DllOverrides.Parse(text)));
        Assert.Null(DllOverrides.Format([]));

        Assert.Equal("version=b;winmm=n,b", DllOverrides.Merge("version=b", "Version=n,b;winmm=n,b"));
        Assert.Equal("version=b", DllOverrides.Merge("version=b", null));
    }

    [Theory]
    [InlineData(" version.dll ", "version")]
    [InlineData("api-ms-win-crt", "api-ms-win-crt")]
    [InlineData("a b", null)]
    [InlineData("x=n", null)]
    [InlineData("", null)]
    public void Names_are_checked(string typed, string? name) => Assert.Equal(name, DllOverrides.Normalize(typed));
}
