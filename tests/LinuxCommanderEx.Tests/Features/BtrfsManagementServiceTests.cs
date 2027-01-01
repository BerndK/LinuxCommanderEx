using LinuxCommanderEx.Core.Features.BtrfsManagement;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class BtrfsManagementServiceTests
{
  private const string Filesystems =
    "Label: 'my data'  uuid: aaa-1\n\tTotal devices 2 FS bytes used 144.00KiB\n\tdevid    1 size 200.00MiB used 88.00MiB path /dev/sdb\n\tdevid    2 size 200.00MiB used 88.00MiB path /dev/sdc\n\n"
    + "Label: none  uuid: bbb-2\n\tTotal devices 1 FS bytes used 5.00GiB\n\tdevid    1 size 20.00GiB used 8.00GiB path /dev/sda2\n\n";

  private FakeExecutor _executor = null!;
  private BtrfsManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new BtrfsManagementService(_executor, NullLogger<BtrfsManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetAllFilesystemsAsync_ParsesFilesystemsAndMounts()
  {
    _executor
      .Returns("filesystem show", Filesystems)
      .Returns("findmnt", """
                          TARGET="/" SOURCE="/dev/sda2[/@]" FSROOT="/@" UUID="bbb-2"
                          TARGET="/mnt/my\x20\xc3\xa4" SOURCE="/dev/sdc" FSROOT="/" UUID=""
                          """);

    var filesystems = await _service.GetAllFilesystemsAsync();

    Assert.That(filesystems.Select(f => (f.Label, f.Uuid, f.TotalDevices, f.Used)), Is.EqualTo(new[]
    {
      ("my data", "aaa-1", 2, "144.00KiB"),
      ("", "bbb-2", 1, "5.00GiB"),
    }));
    Assert.That(filesystems[0].Devices, Is.EqualTo(new[] { "/dev/sdb", "/dev/sdc" }));
    Assert.That(filesystems[0].Mounts, Is.EqualTo(new[] { new BtrfsMount("/mnt/my ä", "/") }));
    Assert.That(filesystems[1].Mounts, Is.EqualTo(new[] { new BtrfsMount("/", "/@") }));
  }

  [Test]
  public async Task GetSubvolumesAsync_CombinesListsAndFindsPaths()
  {
    _executor
      .Returns("subvolume list -p", "ID 256 gen 10 parent 5 top level 5 path @\nID 257 gen 10 parent 5 top level 5 path @home\nID 258 gen 9 parent 256 top level 256 path @/snap shots/1\nID 259 gen 9 parent 5 top level 5 path @homework\n")
      .Returns("subvolume list -s", "ID 258 gen 9 cgen 9 top level 256 otime 2026-01-02 10:00:00 path @/snap shots/1\n")
      .Returns("subvolume list -r", "ID 258 gen 9 top level 256 path @/snap shots/1\n");
    var filesystem = new BtrfsFilesystem { Mounts = [new("/", "/@"), new("/home", "/@home")] };

    var subvolumes = await _service.GetSubvolumesAsync(filesystem);

    Assert.That(subvolumes.Select(s => (s.Id, s.Path, s.MountedPath, s.IsSnapshot, s.IsReadOnly, s.CreationTime)), Is.EqualTo(new (string, string, string?, bool, bool, string)[]
    {
      ("5", "", null, false, false, ""),
      ("256", "@", "/", false, false, ""),
      ("258", "@/snap shots/1", "/snap shots/1", true, true, "2026-01-02 10:00:00"),
      ("257", "@home", "/home", false, false, ""),
      ("259", "@homework", null, false, false, ""),
    }));
  }

  [Test]
  public async Task GetSubvolumesAsync_TopLevelMounted()
  {
    _executor.Returns("subvolume list -p", "ID 256 gen 10 parent 5 top level 5 path data\n");

    var subvolumes = await _service.GetSubvolumesAsync(new BtrfsFilesystem { Mounts = [new("/mnt", "/")] });

    Assert.That(subvolumes.Select(s => s.MountedPath), Is.EqualTo(new[] { "/mnt", "/mnt/data" }));
  }

  [Test]
  public async Task GetDiskUsageAsync_ParsesOutput()
  {
    _executor.Returns("filesystem usage",
      "Overall:\n    Device size:\t\t  20.00GiB\n    Device allocated:\t\t   8.02GiB\n    Device unallocated:\t\t  11.98GiB\n    Used:\t\t\t   5.40GiB\n    Free (estimated):\t\t  14.10GiB\t(min: 8.11GiB)\n\nData,single: Size:7.00GiB, Used:4.88GiB (69.71%)\n   /dev/sda2\t   7.00GiB\n\nMetadata,DUP: Size:512.00MiB, Used:266.00MiB (51.95%)\n");

    var usage = await _service.GetDiskUsageAsync("/");

    Assert.That((usage.DeviceSize, usage.Unallocated, usage.Used, usage.Free), Is.EqualTo(("20.00GiB", "11.98GiB", "5.40GiB", "14.10GiB")));
    Assert.That(usage.Allocations, Is.EqualTo(new[]
    {
      new BtrfsAllocation("Data", "single", "7.00GiB", "4.88GiB"),
      new BtrfsAllocation("Metadata", "DUP", "512.00MiB", "266.00MiB"),
    }));
  }

  [Test]
  public void DeleteSubvolumeAsync_TopLevelOrNotMounted_Throws()
  {
    Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteSubvolumeAsync(new BtrfsSubvolume { Id = "5", MountedPath = "/" }));
    Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteSubvolumeAsync(new BtrfsSubvolume { Id = "256" }));
    Assert.That(_executor.Commands, Is.Empty);
  }

  [Test]
  public void CreateSubvolumeAsync_RelativePath_Throws()
  {
    Assert.ThrowsAsync<ArgumentException>(() => _service.CreateSubvolumeAsync("-x"));
    Assert.That(_executor.Commands, Is.Empty);
  }
}
