using LinuxCommanderEx.Core.Features.ServiceManagement;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class ServiceManagementServiceTests
{
  private FakeExecutor _executor = null!;
  private ServiceManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new ServiceManagementService(_executor, NullLogger<ServiceManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetAllUnitsAsync_MergesLoadedUnitsAndUnitFiles()
  {
    _executor
      .Returns("list-units", "ssh.service   loaded    active   running OpenBSD Secure Shell server\nold.service not-found inactive dead old.service\n")
      .Returns("list-unit-files", "ssh.service enabled enabled\nnfs.service disabled enabled\n");

    var units = await _service.GetAllUnitsAsync(UnitType.Service);

    Assert.That(units.Select(u => (u.Name, u.LoadState, u.ActiveState, u.SubState, u.EnabledState, u.Description)), Is.EqualTo(new[]
    {
      ("nfs.service", "", "inactive", "", "disabled", ""),
      ("old.service", "not-found", "inactive", "dead", "", "old.service"),
      ("ssh.service", "loaded", "active", "running", "enabled", "OpenBSD Secure Shell server"),
    }));
    Assert.That(_executor.Commands, Has.All.Contains("--type=service"));
    Assert.That(_executor.Commands[0], Does.Contain("--all").And.Contain("--plain"));
  }

  [Test]
  public async Task GetServiceStatusAsync_ParsesProperties()
  {
    _executor
      .Returns("systemctl show", "Id=ssh.service\nDescription=SSH = secure\nActiveState=active\nMainPID=812\nMemoryCurrent=2048\nCPUUsageNSec=1500000000\n")
      .Returns("journalctl", "line 1\nline 2\n");

    var status = await _service.GetServiceStatusAsync("ssh.service");

    Assert.That(status.Description, Is.EqualTo("SSH = secure"));
    Assert.That(status.MainPid, Is.EqualTo(812));
    Assert.That(status.MemoryBytes, Is.EqualTo(2048));
    Assert.That(status.CpuTime, Is.EqualTo(TimeSpan.FromSeconds(1.5)));
    Assert.That(status.RecentLogs, Has.Count.EqualTo(2));
  }

  [Test]
  public async Task GetServiceStatusAsync_UnknownNumbers_AreNull()
  {
    _executor.Returns("systemctl show", "MainPID=0\nMemoryCurrent=[not set]\nCPUUsageNSec=18446744073709551615\n");

    var status = await _service.GetServiceStatusAsync("ssh.service");

    Assert.That((status.MainPid, status.MemoryBytes, status.CpuTime), Is.EqualTo(((int?)null, (long?)null, (TimeSpan?)null)));
  }

  [TestCase(500, "--lines=500 ")]
  [TestCase(null, "--lines=all ")]
  public async Task GetServiceLogsAsync_LimitsLines(int? lines, string expectedOption)
  {
    _executor.Returns("journalctl", "line 1\nline 2\n");

    var logs = await _service.GetServiceLogsAsync("ssh.service", lines);

    Assert.That(logs, Is.EqualTo(new[] {"line 1", "line 2"}));
    Assert.That(_executor.Commands.Single(), Does.Contain(expectedOption));
  }

  [Test]
  public async Task StartServiceAsync_QuotesName()
  {
    await _service.StartServiceAsync(@"-a\x2db;reboot.service");

    Assert.That(_executor.Commands.Single(), Does.Contain(@"$s systemctl start --no-ask-password -- '-a\x2db;reboot.service'"));
  }

  [Test]
  public void StopServiceAsync_Failure_ThrowsWithErrorOutput()
  {
    _executor.Fails("systemctl stop", "sudo: a password is required");

    var ex = Assert.ThrowsAsync<CommandException>(() => _service.StopServiceAsync("ssh.service"));

    Assert.That(ex!.Message, Does.Contain("Failed to stop ssh.service").And.Contain("a password is required").And.Contain("passwordless sudo"));
  }
}
