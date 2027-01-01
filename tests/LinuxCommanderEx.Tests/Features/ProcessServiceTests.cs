using FluentAssertions;
using LinuxCommanderEx.Core.Features.Processes;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class ProcessServiceTests
{
  private const string Output =
    """
    @@total
    cpu  100 0 100 800 0 0 0 0 50 0
    cpu0 50 0 50 400 0 0 0 0 0 0
    cpu1 50 0 50 400 0 0 0 0 0 0
    @@times
    1 10 20 5
    42 30 10 700
    @@list
          1       0 root   0 Ss    0.1  0.5 12000  3600 /sbin/init splash
         42       1 www-data  -5 R<   12.5  1.5  2048    60 nginx: worker  process
         43       1 root   - S     0.0  0.0     0    60 ended
    """;

  private FakeExecutor _executor = null!;
  private ProcessService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new ProcessService(_executor, NullLogger<ProcessService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetProcessesAsync_ParsesProcesses()
  {
    _executor.Returns("ps -ww", Output);

    var snapshot = await _service.GetProcessesAsync();

    snapshot.Should().BeEquivalentTo(new { TotalTicks = 1000L, Cores = 2 });
    snapshot.Processes.Select(p => p.Pid).Should().Equal([1, 42], "process 43 ended while it was read");
    snapshot.Processes[1].Should().Be(new LinuxProcess
    {
      Pid = 42, ParentPid = 1, User = "www-data", Nice = -5, State = "R<", CpuPercent = 12.5, MemoryPercent = 1.5, MemoryBytes = 2048 * 1024,
      Elapsed = TimeSpan.FromMinutes(1), Command = "nginx: worker  process", CpuTicks = 40, StartTicks = 700
    });
  }

  [Test]
  public void WithUsageSince_CalculatesUsageOfOneCore()
  {
    var old = new ProcessSnapshot([Create(1, 5, 100), Create(2, 6, 500)], 1000, 2);
    var current = new ProcessSnapshot([Create(1, 5, 150), Create(2, 99, 20)], 1200, 2);

    var usage = current.WithUsageSince(old).Processes.Select(p => p.CpuPercent);

    usage.Should().Equal([50, 20], "the second number belongs to a new process");
  }

  [Test]
  public async Task SendSignalAsync_ChecksThatProcessIsTheSame()
  {
    await _service.SendSignalAsync(Create(42, 700, 0), ProcessSignal.KILL);

    _executor.Commands.Single().Should().Contain("/proc/42/stat").And.Contain("\"$started\" = 700").And.Contain("kill -s KILL 42");
  }

  [TestCase(-21)]
  [TestCase(20)]
  public async Task SetNiceAsync_InvalidValue_Throws(int nice)
  {
    await FluentActions.Awaiting(() => _service.SetNiceAsync(Create(1, 1, 0), nice)).Should().ThrowAsync<ArgumentOutOfRangeException>();
    _executor.Commands.Should().BeEmpty();
  }

  private static LinuxProcess Create(int pid, long start, long cpu) => new() { Pid = pid, StartTicks = start, CpuTicks = cpu };
}
