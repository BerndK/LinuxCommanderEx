using FluentAssertions;
using LinuxCommanderEx.Core.Features.DiskManagement;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class DiskManagementServiceTests
{
  private const string Pool =
    """
    {"name":"pve-data-tpool", "path":"/dev/mapper/pve-data-tpool", "type":"lvm", "size":1870000000000, "mountpoints":[null],
     "children":[{"name":"pve-vm--101--disk--0", "path":"/dev/mapper/pve-vm--101--disk--0", "type":"lvm", "size":4294967296, "fstype":null, "mountpoints":[null]}]}
    """;

  private const string Devices =
    $$"""
    {"blockdevices": [
      {"name":"sda", "path":"/dev/sda", "type":"disk", "size":3000592982016, "ro":false, "rm":true, "model":"Backup Disk ", "tran":"usb", "mountpoints":[null],
       "children":[
         {"name":"sda1", "path":"/dev/sda1", "type":"part", "size":3000591450112, "ro":false, "rm":false, "fstype":"btrfs", "label":"NASBackup", "uuid":"9f72",
          "fssize":"1000", "fsused":"254", "fsavail":"700", "parttypename":"Linux filesystem", "mountpoints":["/mnt/NASBackup_btrfs", "/mnt/NASBackup"]}
       ]},
      {"name":"nvme0n1p3", "path":"/dev/nvme0n1p3", "type":"part", "size":1999000000000, "mountpoints":[null],
       "children":[
         {"name":"pve-swap", "path":"/dev/mapper/pve-swap", "type":"lvm", "size":8053063680, "fstype":"swap", "mountpoints":["[SWAP]"]},
         {"name":"pve-data_tmeta", "path":"/dev/mapper/pve-data_tmeta", "type":"lvm", "size":17000000000, "mountpoints":[null], "children":[{{Pool}}]},
         {"name":"pve-data_tdata", "path":"/dev/mapper/pve-data_tdata", "type":"lvm", "size":1870000000000, "mountpoints":[null], "children":[{{Pool}}]}
       ]}
    ]}
    """;

  private FakeExecutor _executor = null!;
  private DiskManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new DiskManagementService(_executor, NullLogger<DiskManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetDevicesAsync_ParsesTree()
  {
    _executor.Returns("lsblk", Devices);

    var devices = await _service.GetDevicesAsync();

    devices.Select(d => d.Name).Should().Equal("sda", "nvme0n1p3");
    devices[0].Should().BeEquivalentTo(new { Type = "disk", Size = 3000592982016, IsRemovable = true, IsReadOnly = false, Model = "Backup Disk", Transport = "usb", IsMounted = false });
    var partition = devices[0].Children.Single();
    partition.MountPoints.Should().Equal("/mnt/NASBackup_btrfs", "/mnt/NASBackup");
    partition.Usage.Should().Be(new DiskUsage(1000, 254, 700));
    partition.Usage!.UsedPercent.Should().Be(25);
    partition.IsMounted.Should().BeTrue();

    var volumes = devices[1].Children;
    volumes[0].MountPoints.Should().Equal("[SWAP]");
    volumes[0].IsMounted.Should().BeFalse();
    volumes.Skip(1).Select(v => v.Children.Single().Children.Single().Name)
      .Should().Equal("pve-vm--101--disk--0", "pve-vm--101--disk--0");
  }

  [Test]
  public async Task GetDevicesAsync_AddsAttributesOfBlkid()
  {
    _executor
      .Returns("lsblk", Devices)
      .Returns("blkid", "DEVNAME=/dev/mapper/pve-vm--101--disk--0\nUUID=bc5d\nTYPE=ext4\n\nDEVNAME=/dev/sda1\nLABEL=other\nUUID_SUB=8a93\nPARTLABEL=Linux\\ filesystem\nTYPE=btrfs\n");

    var devices = await _service.GetDevicesAsync();

    var partition = devices[0].Children.Single();
    partition.Label.Should().Be("NASBackup", "lsblk has priority");
    partition.PartitionLabel.Should().Be("Linux filesystem");
    partition.Attributes.Should().Contain("UUID_SUB", "8a93");
    var volume = devices[1].Children[1].Children.Single().Children.Single();
    (volume.FsType, volume.Uuid).Should().Be(("ext4", "bc5d"));
  }

  [Test]
  public async Task GetDevicesAsync_OldVersion_ParsesTextsAndSingleMountPoint()
  {
    _executor.Returns("lsblk", """
      {"blockdevices": [
        {"name":"sda1", "path":"/dev/sda1", "type":"part", "size":"1024", "ro":"1", "rm":"0", "fssize":null, "mountpoint":"/"},
        {"name":"sda2", "path":"/dev/sda2", "type":"part", "size":"2048", "ro":"0", "rm":"0", "fssize":null, "mountpoint":null}
      ]}
      """);

    var devices = await _service.GetDevicesAsync();

    devices.Select(d => (d.Size, d.IsReadOnly, d.IsRemovable, d.Usage)).Should().Equal((1024, true, false, null), (2048, false, false, null));
    devices[0].MountPoints.Should().Equal("/");
    devices[1].MountPoints.Should().BeEmpty();
  }

  [Test]
  public async Task GetDevicesAsync_NoOutput_ReturnsEmptyList()
  {
    (await _service.GetDevicesAsync()).Should().BeEmpty();
  }

  [Test]
  public async Task GetDevicesAsync_LsblkFails_Throws()
  {
    _executor.Fails("lsblk", "not permitted");

    await _service.Invoking(s => s.GetDevicesAsync()).Should().ThrowAsync<CommandException>().WithMessage("*not permitted*");
  }
}
