using Vintner.Core.Diagnostics;

namespace Vintner.Core.Tests.Diagnostics;

public class LogFilterTests
{
    [Fact]
    public void Parses_logcat_filter_specs()
    {
        var filter = LogFilter.Parse(LogPriority.Info, "Launching:V steam:D", "Http:S");

        Assert.Equal(LogPriority.Verbose, filter.For("Launching"));
        Assert.Equal(LogPriority.Debug, filter.For("Steam"));
        Assert.Equal(LogPriority.Info, filter.For("Runners"));
        Assert.True(filter.Allows("Steam", LogPriority.Debug));
        Assert.False(filter.Allows("Runners", LogPriority.Debug));
        Assert.False(filter.Allows("Http", LogPriority.Fatal));
        Assert.Equal(LogPriority.Verbose, filter.Lowest);
    }

    [Fact]
    public void A_later_default_replaces_earlier_entries_and_bad_entries_are_ignored()
    {
        var filter = LogFilter.Parse(LogPriority.Info, "Steam:D", "*:W nonsense Tasks:X Tasks:E");

        Assert.Equal(LogPriority.Warn, filter.Default);
        Assert.Equal(LogPriority.Warn, filter.For("Steam"));
        Assert.Equal(LogPriority.Error, filter.For("Tasks"));
        Assert.Equal("Tasks:E *:W", filter.ToString());
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("Steam:D Launching:V", true)]
    [InlineData("Steam:D,Tasks:e", true)]
    [InlineData("Steam", false)]
    [InlineData("Steam:X", false)]
    [InlineData(":D", false)]
    public void Validates_user_input(string spec, bool valid) => Assert.Equal(valid, LogFilter.IsValid(spec));

    [Theory]
    [InlineData(null, "App")]
    [InlineData("Vintner.Core.Steam.SteamService", "Steam")]
    [InlineData("Vintner.Core.Tracking.GameSessionService", "Tracking")]
    [InlineData("Vintner.Infrastructure.Net.GitHubReleaseClient", "Net")]
    [InlineData("Vintner.Platform.Linux.Processes.LinuxGameProcessHost", "Processes")]
    [InlineData("Vintner.Services.AppearanceService", "UI")]
    [InlineData("Vintner.ViewModels.Pages.SettingsPageViewModel", "UI")]
    [InlineData("Vintner.Program", "App")]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", "Database")]
    [InlineData("Microsoft.Hosting.Lifetime", "Host")]
    [InlineData("System.Net.Http.HttpClient.Default", "Http")]
    public void Tags_come_from_the_module(string? category, string tag) => Assert.Equal(tag, LogTags.For(category));
}

public sealed class GraphicsInfoTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vintner-gpu-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string path, string text)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    [Fact]
    public void Describes_gpus_drivers_and_vulkan()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Reads Linux /sys and /proc.");
        Write("proc/sys/kernel/osrelease", "6.12.1-arch1\n");
        Write("proc/driver/nvidia/version", "NVRM version: NVIDIA UNIX Open Kernel Module for x86_64  620.85.02  Release Build  (root@)\n");
        Write("sys/devices/pci0/0000:01:00.0/vendor", "0x10de\n");
        Write("sys/devices/pci0/0000:01:00.0/device", "0x2684\n");
        Directory.CreateDirectory(Path.Combine(_root, "sys/bus/pci/drivers/nvidia"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "sys/devices/pci0/0000:01:00.0/driver"), Path.Combine(_root, "sys/bus/pci/drivers/nvidia"));
        Directory.CreateDirectory(Path.Combine(_root, "sys/class/drm/card0"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "sys/class/drm/card0/device"), Path.Combine(_root, "sys/devices/pci0/0000:01:00.0"));
        Directory.CreateDirectory(Path.Combine(_root, "sys/class/drm/card0-DP-1"));
        Write("usr/share/vulkan/icd.d/nvidia_icd.json", "{}");
        Write("usr/share/vulkan/icd.d/lvp_icd.x86_64.json", "{}");

        Assert.Equal(
        [
            "Kernel:    6.12.1-arch1",
            "GPU:       NVIDIA (10de:2684) nvidia",
            "NVIDIA:    driver 620.85.02",
            "Vulkan:    lvp (software rendering), nvidia",
        ], GraphicsInfo.Collect(_root));
        Assert.Equal(["10de"], GraphicsInfo.GpuVendors(_root));

        // A laptop with two GPUs (shown the NVIDIA PRIME option).
        Write("sys/class/drm/card1/device/vendor", "0x8086\n");
        Assert.Equal(["10de", "8086"], GraphicsInfo.GpuVendors(_root));
    }

    [Fact]
    public void Says_when_there_is_no_vulkan_driver()
    {
        Assert.Contains("Vulkan:    no Vulkan driver found (DXVK/VKD3D cannot work)", GraphicsInfo.Collect(_root));
    }
}
