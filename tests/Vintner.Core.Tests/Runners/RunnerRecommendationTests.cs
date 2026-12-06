using Vintner.Core.Runners;

namespace Vintner.Core.Tests.Runners;

public class RunnerRecommendationTests
{
    [Theory]
    [InlineData("NAME=\"CachyOS Linux\"\nID=cachyos\nID_LIKE=arch\n", true)]
    [InlineData("NAME=\"Something\"\nID=\"custom\"\nID_LIKE=\"cachyos arch\"\n", true)]
    [InlineData("NAME=\"Arch Linux\"\nID=arch\n", false)]
    [InlineData("ID=fedora\nVERSION_ID=43\n", false)]
    [InlineData(null, false)]
    public void Detects_cachyos(string? osRelease, bool expected) => Assert.Equal(expected, RunnerRecommendation.IsCachyOs(osRelease));

    [Fact]
    public void Recommends_proton_cachyos_on_cachyos_and_ge_proton_elsewhere()
    {
        Assert.Equal(RunnerRecommendation.CachyOsProtonId, RunnerRecommendation.Recommended(RunnerSources.All, "ID=cachyos")!.Id);
        Assert.Equal(RunnerRecommendation.GeProtonId, RunnerRecommendation.Recommended(RunnerSources.All, "ID=ubuntu")!.Id);
    }
}
