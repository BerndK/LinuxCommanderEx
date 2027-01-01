using FluentAssertions;
using LinuxCommanderEx.Core.Features.SystemInfo;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class SystemInfoServiceTests
{
  private FakeExecutor _executor = null!;
  private SystemInfoService _service = null!;

  [SetUp]
  public void Setup()
  {
    _executor = new FakeExecutor();
    _service = new SystemInfoService(_executor, NullLogger<SystemInfoService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetSystemInfoAsync_ReturnsData()
  {
    _executor
      .Returns("hostname", "test-server\n")
      .Returns("uptime -p", "up 5 days\n")
      .Returns("top -bn1", "1.5\n")
      .Returns("free -b", "Mem:  1000  400  600\n")
      .Returns("df -hT", "/dev/sda1 ext4 50G 25G 23G 52% /\n");

    var data = await _service.GetSystemInfoAsync();

    Assert.That(data.Hostname, Is.EqualTo("test-server"));
    Assert.That(data.Uptime, Is.EqualTo("up 5 days"));
    Assert.That(data.CpuUsage, Is.EqualTo(1.5));
    Assert.That((data.Memory.Total, data.Memory.Used, data.Memory.Free), Is.EqualTo((1000, 400, 600)));
    Assert.That(data.Disks!.Single().MountPoint, Is.EqualTo("/"));
  }

  [Test]
  public async Task GetSystemInfoAsync_ReturnsVersionsInOrder()
  {
    _executor.Returns("os-release",
      "Distribution: Debian GNU/Linux 12 (bookworm)\nKernel build: #1 SMP Thu Jan 1 10:20:30 UTC 2026\n");

    var data = await _service.GetSystemInfoAsync();

    data.Versions.Should().BeEquivalentTo(new[]
    {
      new VersionInfo { Name = "Distribution", Version = "Debian GNU/Linux 12 (bookworm)" },
      new VersionInfo { Name = "Kernel build", Version = "#1 SMP Thu Jan 1 10:20:30 UTC 2026" }
    }, options => options.WithStrictOrdering());
  }

  [Test]
  public async Task GetSystemInfoAsync_ReturnsToolVersions()
  {
    _executor.Returns("pveversion", "Bash: GNU bash, version 5.2.15\n");

    var data = await _service.GetSystemInfoAsync();

    data.ToolVersions.Should().ContainSingle().Which.Version.Should().Be("GNU bash, version 5.2.15");
  }

  [Test]
  public async Task GetSystemInfoAsync_ReportsEachPart()
  {
    _executor.Fails("ip -4", "sh: ip: not found");
    var reported = new List<SystemInfoParts>();

    var data = await _service.GetSystemInfoAsync(d => reported.Add(d.LoadedParts));

    var allParts = Enum.GetValues<SystemInfoParts>().Aggregate((a, b) => a | b);
    reported.Should().HaveCount(10).And.OnlyHaveUniqueItems();
    reported[^1].Should().Be(allParts, "a failed part is not loading anymore");
    data.LoadedParts.Should().Be(allParts);
  }

  [Test]
  public async Task GetSystemInfoAsync_SlowCommand_ReportsTheRestBefore()
  {
    var slowCommand = new TaskCompletionSource();
    using var executor = new SlowExecutor("pveversion", slowCommand.Task);
    var service = new SystemInfoService(executor, NullLogger<SystemInfoService>.Instance);
    var restLoaded = new TaskCompletionSource<SystemInfoParts>();
    var count = 0;

    var load = service.GetSystemInfoAsync(d =>
    {
      if (++count == 9) restLoaded.SetResult(d.LoadedParts);
    });

    var parts = await restLoaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
    parts.Should().NotHaveFlag(SystemInfoParts.ToolVersions);
    load.IsCompleted.Should().BeFalse();

    slowCommand.SetResult();
    (await load).LoadedParts.Should().HaveFlag(SystemInfoParts.ToolVersions);
  }

  /// <summary>
  /// Returns empty results, but waits before it returns that of one command
  /// </summary>
  private class SlowExecutor(string commandPart, Task delay) : CommandExecutorBase(NullLogger.Instance)
  {
    protected override async Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken)
    {
      if (command.Contains(commandPart))
        await delay;
      return new CommandResult();
    }
  }

  [Test]
  public async Task GetDistributionAsync_ReturnsName()
  {
    _executor.Returns("os-release", "Debian GNU/Linux 12 (bookworm)\n");

    (await _service.GetDistributionAsync()).Should().Be("Debian GNU/Linux 12 (bookworm)");
    _executor.Commands.Should().ContainSingle();
  }

  [Test]
  public async Task GetDistributionAsync_MissingFile_Throws()
  {
    _executor.Fails("os-release", "os-release is missing");

    var act = () => _service.GetDistributionAsync();

    await act.Should().ThrowAsync<CommandException>().WithMessage("*os-release is missing*");
  }

  [Test]
  public async Task GetSystemInfoAsync_DoesNotDependOnLanguage()
  {
    await _service.GetSystemInfoAsync();

    Assert.That(_executor.Commands, Is.Not.Empty.And.All.Contains("LC_ALL=C.UTF-8"));
  }

  [Test]
  public async Task GetSystemInfoAsync_MissingCommands_ReturnsTheRest()
  {
    _executor
      .Fails("hostname", "sh: hostname: not found")
      .Fails("ip -4", "sh: ip: not found")
      .Returns("uptime -p", "up 5 days\n");

    var data = await _service.GetSystemInfoAsync();

    Assert.That(data.Hostname, Is.Empty);
    Assert.That(data.IpAddresses, Is.Null);
    Assert.That(data.Uptime, Is.EqualTo("up 5 days"));
  }

  [Test]
  public void GetSystemInfoAsync_NothingWorks_Throws()
  {
    _executor.Fails("", "no shell");

    var ex = Assert.ThrowsAsync<CommandException>(() => _service.GetSystemInfoAsync());

    Assert.That(ex!.Message, Does.Contain("no shell"));
  }
}
