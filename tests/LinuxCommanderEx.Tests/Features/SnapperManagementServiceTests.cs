using LinuxCommanderEx.Core.Features.SnapperManagement;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class SnapperManagementServiceTests
{
  private FakeExecutor _executor = null!;
  private SnapperManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new SnapperManagementService(_executor, NullLogger<SnapperManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetAllConfigsAsync_ParsesCsv()
  {
    _executor.Returns("list-configs", "config,subvolume\nroot,/\nhome,/home\n");

    Assert.That(await _service.GetAllConfigsAsync(), Is.EqualTo(new[] { new SnapperConfig("root", "/"), new SnapperConfig("home", "/home") }));
  }

  [Test]
  public async Task GetSnapshotsAsync_ParsesCsvByColumnName()
  {
    _executor.Returns("list --columns",
      "number,type,pre-number,date,user,used-space,cleanup,description\n0,single,,,root,,,current\n1,pre,,2026-01-02 10:11:12,root,1.50 MiB,number,\"apt, \"\"x\"\"\"\n2,post,1,2026-01-02 10:12:00,root,,number,\n");

    var snapshots = await _service.GetSnapshotsAsync("root");

    Assert.That(snapshots[0], Is.EqualTo(new SnapperSnapshot { Number = 0, Type = "single", User = "root", Description = "current" }));
    Assert.That(snapshots[1], Is.EqualTo(new SnapperSnapshot
    {
      Number = 1, Type = "pre", Date = new DateTime(2026, 1, 2, 10, 11, 12), User = "root",
      UsedSpace = "1.50 MiB", Cleanup = "number", Description = "apt, \"x\""
    }));
    Assert.That(snapshots[2].PreNumber, Is.EqualTo(1));
  }

  [Test]
  public async Task CreateSnapshotAsync_QuotesDescription()
  {
    await _service.CreateSnapshotAsync("root", "a\" $(reboot)", "number");

    Assert.That(_executor.Commands.Single(), Does.Contain("$s snapper -c 'root' create -d 'a\" $(reboot)' -c 'number'"));
  }

  [Test]
  public async Task GetDifferencesAsync_KeepsSpacesInPaths()
  {
    _executor.Returns("status 1..0", "c..... /etc/hosts\n+..... /home/a b\n");

    Assert.That(await _service.GetDifferencesAsync("root", 1, 0), Is.EqualTo(new[]
    {
      new SnapshotDifference("c.....", "/etc/hosts"), new SnapshotDifference("+.....", "/home/a b"),
    }));
  }
}
