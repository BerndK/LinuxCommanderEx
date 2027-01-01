using System.Text;
using LinuxCommanderEx.Core.Features.MountManagement;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class MountManagementServiceTests
{
  private static readonly MountData Usb = new("/dev/sdb1", "/mnt/usb", "ext4", "noexec,ro");

  private FakeExecutor _executor = null!;
  private MountManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new MountManagementService(_executor, NullLogger<MountManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetAllAsync_MergesActiveMountsAndFstab()
  {
    const string fstab = "UUID=AB / ext4 defaults 0 1\n/dev/sdb1 /data xfs noexec 0 0\n/dev/sdc1 /backup ext4 noauto 0 0\n";
    _executor
      .Returns("findmnt --kernel", """
        {"filesystems": [
          {"id":1, "target":"/", "source":"/dev/sda1", "fstype":"ext4", "options":"rw,relatime", "propagation":"shared", "uuid":"ab", "label":null},
          {"id":2, "target":"/proc", "source":"proc", "fstype":"proc", "options":"rw", "propagation":"shared", "uuid":null, "label":null},
          {"id":3, "target":"/data", "source":"/dev/sdb1", "fstype":"xfs", "options":"rw,relatime", "propagation":"shared", "uuid":null, "label":null},
          {"id":4, "target":"/mnt/usb", "source":"/dev/sdd1", "fstype":"vfat", "options":"rw", "propagation":"shared", "uuid":null, "label":"USB"},
          {"id":5, "target":"/srv/x", "source":"/dev/sde1", "fstype":"ext4", "options":"rw", "propagation":"shared", "uuid":null, "label":null}
        ]}
        """)
      .Returns("systemctl show", "Where=/\nFragmentPath=/run/systemd/generator/-.mount\nSourcePath=/etc/fstab\n\nWhere=/srv/x\nFragmentPath=/etc/systemd/system/srv-x.mount\n")
      .Returns("base64", Convert.ToBase64String(Encoding.UTF8.GetBytes(fstab)));

    var overview = await _service.GetAllAsync();

    Assert.That(overview.Fstab, Is.EqualTo(fstab));
    Assert.That(overview.Mounts.Select(m => (m.Target, m.State, m.Origin, m.IsSystem)), Is.EqualTo(new[]
    {
      ("/", MountState.Mounted, MountOrigin.Fstab, false),
      ("/backup", MountState.NotMounted, MountOrigin.Fstab, false),
      ("/data", MountState.Different, MountOrigin.Fstab, false),
      ("/mnt/usb", MountState.Mounted, MountOrigin.Temporary, false),
      ("/proc", MountState.Mounted, MountOrigin.Temporary, true),
      ("/srv/x", MountState.Mounted, MountOrigin.SystemdUnit, false),
    }));
  }

  [Test]
  public async Task GetDevicesAsync_SkipsDevicesThatCannotBeMounted()
  {
    _executor.Returns("lsblk", """
      NAME="/dev/sda" FSTYPE="" SIZE="10G" LABEL="" UUID="" MOUNTPOINT=""
      NAME="/dev/sda1" FSTYPE="ext4" SIZE="9G" LABEL="my disk" UUID="1-2" MOUNTPOINT="/"
      NAME="/dev/sda2" FSTYPE="swap" SIZE="1G" LABEL="" UUID="3-4" MOUNTPOINT="[SWAP]"
      """);

    Assert.That(await _service.GetDevicesAsync(), Is.EqualTo(new[] { new BlockDevice("/dev/sda1", "ext4", "9G", "my disk", "1-2", "/") }));
  }

  [Test]
  public void AddAsync_MountFails_UndoesFstabAndFolder()
  {
    _executor
      .Returns("mkdir", "/mnt/usb\n/mnt\n")
      .Fails("$s mount -t", "bad superblock");
    var change = new FileChange("/etc/fstab", "old", "new");

    var error = Assert.ThrowsAsync<CommandException>(() =>
      _service.AddAsync(new NewMount(Usb, true, change, new FolderPermissions("root", "root", "700"))));

    Assert.That(error!.Message, Does.Contain("bad superblock"));
    Assert.That(_executor.Inputs.OfType<string>(), Is.EqualTo(new[] { "new", "old" }.Select(c => Convert.ToBase64String(Encoding.UTF8.GetBytes(c)) + "\n")));
    Assert.That(_executor.Commands[^1], Does.Contain("rmdir -- '/mnt/usb' '/mnt'"));
  }

  [Test]
  public async Task UpdateAsync_OnlyOptions_Remounts()
  {
    var mount = new MountEntry { Active = Usb };
    await _service.UpdateAsync(mount, Usb with { Options = "ro" }, null, true, null);

    Assert.That(_executor.Commands.Single(), Does.Contain("mount -o 'remount,ro,exec' -- '/dev/sdb1' '/mnt/usb'"));
  }

  [Test]
  public void UpdateAsync_OtherSourceFails_RestoresOldMount()
  {
    _executor.Fails("'/dev/new' '/mnt/usb'", "no such device");
    var mount = new MountEntry { Active = Usb };
    Assert.ThrowsAsync<CommandException>(() => _service.UpdateAsync(mount, Usb with { Source = "/dev/new" }, null, true, null));

    Assert.That(_executor.Commands[0], Does.Contain("umount -- '/mnt/usb'"));
    Assert.That(_executor.Commands[^1], Does.Contain("mount -t 'ext4' -o 'noexec,ro' -- '/dev/sdb1' '/mnt/usb'"));
  }

  [Test]
  public void UnmountAsync_Busy_ReportsProcesses()
  {
    _executor.Fails("umount", "umount: /mnt/usb: target is busy.").Returns("/proc/", "  42 bob  vim x\n");
    var error = Assert.ThrowsAsync<MountBusyException>(() => _service.UnmountAsync("/mnt/usb"));
    Assert.That(error!.Processes, Is.EqualTo(new[] { "42 bob  vim x" }));
  }

  [Test]
  public void UnmountAsync_OtherErrorOfBusyFolder_Throws()
  {
    _executor.Fails("umount", "umount: /mnt/busy: not mounted.");
    Assert.ThrowsAsync<CommandException>(() => _service.UnmountAsync("/mnt/busy"));
  }

  [Test]
  public void UnmountAsync_Root_Throws()
  {
    Assert.ThrowsAsync<InvalidOperationException>(() => _service.UnmountAsync("/"));
    Assert.That(_executor.Commands, Is.Empty);
  }

  [Test]
  public async Task SaveCredentialsAsync_PassesPasswordOnlyAsInput()
  {
    var path = await _service.SaveCredentialsAsync("/mnt/my share", new CifsCredentials("bob", "s3cret"));

    Assert.That(path, Does.StartWith("/etc/cifs-credentials/mnt-my-share-"));
    Assert.That(_executor.Commands.Single(), Does.Not.Contain("s3cret"));
    Assert.That(_executor.Inputs.Single(), Is.EqualTo("username=bob\npassword=s3cret\n"));
  }

  [Test]
  public async Task SaveFstabAsync_DeletesUnusedCredentials()
  {
    const string line = "//a/b /mnt/b cifs credentials=/etc/cifs-credentials/mnt-b-1 0 0\n";
    await _service.SaveFstabAsync(new FileChange("/etc/fstab", line, ""));
    Assert.That(_executor.Commands[^1], Does.Contain("rm -f -- '/etc/cifs-credentials/mnt-b-1'"));
  }
}
