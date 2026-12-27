using Ordoa.Core.Models;

namespace Ordoa.Core.Tests;

public sealed class VolumeTests
{
    [Fact]
    public void GetVolumes_ReturnsUsableNamesWithoutThrowing()
    {
        var volumes = VolumeService.GetVolumes();

        Assert.NotNull(volumes);
        Assert.All(volumes, volume =>
        {
            Assert.False(string.IsNullOrWhiteSpace(volume.Name));
            Assert.DoesNotContain("\n", volume.Name);
            Assert.DoesNotContain("\r", volume.Name);
        });
        if (OperatingSystem.IsMacOS())
        {
            Assert.All(volumes, volume =>
            {
                Assert.False(volume.Name.StartsWith("/Volumes/", StringComparison.Ordinal));
                if (volume.MountPoint != "/")
                    Assert.False(string.IsNullOrWhiteSpace(volume.Name));
            });
        }
    }

    [Fact]
    public void VolumeCapabilities_DistinguishDiskImageRemovableNetworkAndSystem()
    {
        var diskImage = Create(VolumeKind.DiskImage);
        var removable = Create(VolumeKind.Removable);
        var network = Create(VolumeKind.Network);
        var system = Create(VolumeKind.System, isSystem: true);

        Assert.False(system.CanUnmount);
        Assert.False(system.CanEject);
        Assert.False(system.CanDisconnect);

        Assert.True(network.CanDisconnect);
        Assert.False(network.CanUnmount);
        Assert.False(network.CanEject);

        if (OperatingSystem.IsMacOS())
        {
            Assert.True(diskImage.CanEject);
            Assert.False(diskImage.CanUnmount);
            Assert.True(removable.CanEject);
            Assert.False(removable.CanUnmount);
        }
        else if (OperatingSystem.IsWindows())
        {
            Assert.True(diskImage.CanEject);
            Assert.True(removable.CanEject);
        }
    }

    [Fact]
    public void VolumeKindLabels_AreLocalizedAndNotEmptyForKnownKinds()
    {
        foreach (var kind in new[]
                 {
                     VolumeKind.Fixed,
                     VolumeKind.Removable,
                     VolumeKind.DiskImage,
                     VolumeKind.Network,
                     VolumeKind.Optical,
                 })
        {
            Assert.False(string.IsNullOrWhiteSpace(Create(kind).KindLabel));
        }
        Assert.Equal(string.Empty, Create(VolumeKind.System, isSystem: true).KindLabel);
    }

    private static VolumeInfo Create(VolumeKind kind, bool isSystem = false)
        => new(isSystem ? "System" : kind.ToString(), "/Volumes/test", "apfs",
            kind is VolumeKind.Removable or VolumeKind.DiskImage or VolumeKind.Optical,
            kind == VolumeKind.Network, isSystem, 1024, 2048)
        {
            Kind = kind,
            Device = "/dev/disk9s1",
            IsMounted = true,
        };
}
