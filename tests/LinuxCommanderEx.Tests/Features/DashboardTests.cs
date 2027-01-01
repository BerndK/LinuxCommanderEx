using FluentAssertions;
using LinuxCommanderEx.Core.Features.Dashboard;
using LinuxCommanderEx.Core.Features.Logs;
using LinuxCommanderEx.Core.Features.Packages;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class DashboardTests
{
  [Test]
  public async Task GetHealthAsync_ParsesAllParts()
  {
    using var executor = new FakeExecutor().Returns("/proc/loadavg", """
      @@host
      server1
      @@uptime
      93784.55 1000.0
      @@load
      0.52 0.58 0.59 1/977 12345
      @@memory
      MemTotal:        1000 kB
      MemFree:          100 kB
      MemAvailable:     250 kB
      SwapTotal:        200 kB
      SwapFree:         150 kB
      @@filesystems
      Filesystem     Type 1-blocks Used Available Capacity Mounted on
      /dev/sda1      ext4     1000  800       100      89% /
      /dev/sda1      ext4     1000  800       100      89% /var/lib/docker
      tmpfs          tmpfs     100  100         0     100% /run
      //nas/data     cifs     2000  500      1500      25% /mnt/my data
      @@failed
      systemd
      nginx.service loaded failed failed Web server
      @@errors
      journal
      {"__CURSOR":"a","__REALTIME_TIMESTAMP":"1700000000000000","PRIORITY":"3","_SYSTEMD_UNIT":"ssh.service","MESSAGE":"bad"}
      @@cpu
      cpu  100 0 100 800 0 0 0 0 0 0
      cpu0 100 0 100 800 0 0 0 0 0 0
      @@cpu2
      cpu  150 0 150 900 0 0 0 0 0 0
      """);
    var service = new DashboardService(executor, new PackageService(executor, NullLogger<PackageService>.Instance), NullLogger<DashboardService>.Instance);

    var health = await service.GetHealthAsync();

    health.Should().BeEquivalentTo(new
    {
      HostName = "server1", Load = "0.52 0.58 0.59", CpuPercent = 50.0, Cores = 1, MemoryPercent = 75.0, SwapPercent = 25.0,
      FailedUnits = new[] {"nginx.service"}
    });
    health.Uptime.Days.Should().Be(1);
    health.Filesystems.Should().Equal(new FilesystemUsage("/", "ext4", 900, 800), new FilesystemUsage("/mnt/my data", "cifs", 2000, 500));
    health.Errors.Should().ContainSingle().Which.Message.Should().Be("bad");
  }

  [Test]
  public async Task GetHealthAsync_WithoutSystemd_ReturnsNull()
  {
    using var executor = new FakeExecutor().Returns("/proc/loadavg", "@@host\nx\n@@failed\n@@errors\n");
    var service = new DashboardService(executor, new PackageService(executor, NullLogger<PackageService>.Instance), NullLogger<DashboardService>.Instance);

    var health = await service.GetHealthAsync();

    health.FailedUnits.Should().BeNull();
    health.Errors.Should().BeNull();
    health.CpuPercent.Should().BeNull();
  }

  [Test]
  public async Task GetMaintenanceAsync_UnknownPackageManager_ReturnsNull()
  {
    using var executor = new FakeExecutor();
    var service = new DashboardService(executor, new PackageService(executor, NullLogger<PackageService>.Instance), NullLogger<DashboardService>.Instance);

    (await service.GetMaintenanceAsync()).Should().Be(new MaintenanceState(null, null));
  }

  [Test]
  public void Evaluate_Healthy_ReturnsNothing() =>
    HealthEvaluator.Evaluate(new SystemHealth { CpuPercent = 10, MemoryTotal = 100, MemoryUsed = 50, FailedUnits = [] }, new MaintenanceState(new([], true), false))
      .Should().BeEmpty();

  [Test]
  public void Evaluate_ReturnsMostImportantFirst()
  {
    var health = new SystemHealth
    {
      CpuPercent = 90,
      Filesystems = [new("/", "ext4", 100, 96), new("/home", "ext4", 100, 50)],
      FailedUnits = ["nginx.service"],
      Errors = [new LogEntry("a", default, LogPriority.Error, "ssh.service", "sshd", "1", "bad\nmore")]
    };
    var maintenance = new MaintenanceState(new PackageUpdates([new("a", "1", "2", "", true), new("b", "1", "2", "", false)], true), true);

    HealthEvaluator.Evaluate(health, maintenance).Select(i => (i.Severity, i.Area, i.Subject)).Should().Equal(
      (Severity.Critical, HealthArea.Filesystem, "/"),
      (Severity.Critical, HealthArea.Service, "nginx.service"),
      (Severity.Warning, HealthArea.Processor, "CPU"),
      (Severity.Warning, HealthArea.Updates, "Updates"),
      (Severity.Warning, HealthArea.Reboot, "Reboot"),
      (Severity.Info, HealthArea.Log, "ssh.service"));
  }
}
