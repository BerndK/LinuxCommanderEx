using FluentAssertions;
using LinuxCommanderEx.Core.Features.Logs;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class LogServiceTests
{
  private FakeExecutor _executor = null!;
  private LogService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new LogService(_executor, NullLogger<LogService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetEntriesAsync_ParsesJson()
  {
    _executor.Returns("journalctl", """
      {"__CURSOR":"s=1;i=a","__REALTIME_TIMESTAMP":"1700000000123456","PRIORITY":"3","_SYSTEMD_UNIT":"ssh.service","SYSLOG_IDENTIFIER":"sshd","_PID":"42","MESSAGE":"failed\nsecond line"}
      {"__CURSOR":"s=1;i=b","__REALTIME_TIMESTAMP":"1700000001000000","PRIORITY":"6","UNIT":"cron.service","_SYSTEMD_UNIT":"init.scope","_COMM":"systemd","MESSAGE":[195,164,33]}
      damaged line
      {"damaged
      {"__CURSOR":"s=1;i=c","__REALTIME_TIMESTAMP":"1700000002000000","MESSAGE":null}
      """);

    var entries = await _service.GetEntriesAsync(new LogQuery(LogPeriod.Today));

    entries.Should().HaveCount(3);
    entries[0].Should().Be(new LogEntry("s=1;i=a", DateTimeOffset.FromUnixTimeMilliseconds(1700000000123).LocalDateTime.AddMicroseconds(456),
      LogPriority.Error, "ssh.service", "sshd", "42", "failed\nsecond line"));
    entries[1].Should().BeEquivalentTo(new { Unit = "cron.service", Identifier = "systemd", Message = "ä!", Priority = LogPriority.Info });
    entries[2].Message.Should().BeEmpty();
  }

  [TestCase(LogPeriod.LastHour, "--since=-1h")]
  [TestCase(LogPeriod.ThisBoot, "--boot")]
  [TestCase(LogPeriod.LastWeek, "--since=-7d")]
  public async Task GetEntriesAsync_UsesPeriodAndPriority(LogPeriod period, string option)
  {
    await _service.GetEntriesAsync(new LogQuery(period, LogPriority.Warning, MaxEntries: 50));

    _executor.Commands.Single().Should().Contain(option).And.Contain("--priority=4").And.Contain("--lines=50");
  }

  [Test]
  public async Task GetEntriesAsync_QuotesHostileValues()
  {
    await _service.GetEntriesAsync(new LogQuery(LogPeriod.All, Unit: "-x; $(reboot)", Text: "a.b $(id) ';"));

    _executor.Commands.Single().Should().Contain("--unit='-x; $(reboot)'").And.Contain("--grep='a\\.b\\ \\$\\(id\\)\\ ");
  }

  [Test]
  public async Task GetEntriesAsync_NothingFound_ReturnsEmptyList()
  {
    _executor.Fails("--grep", "");

    (await _service.GetEntriesAsync(new LogQuery(LogPeriod.Today, Text: "missing"))).Should().BeEmpty();
  }

  [Test]
  public async Task GetEntriesAsync_OtherError_Throws()
  {
    _executor.Fails("--grep", "Failed to open the journal");

    await FluentActions.Awaiting(() => _service.GetEntriesAsync(new LogQuery(LogPeriod.Today, Text: "x")))
      .Should().ThrowAsync<Exception>().WithMessage("*Failed to open the journal*");
  }

  [Test]
  public async Task GetNewEntriesAsync_ReadsBehindCursor()
  {
    await _service.GetNewEntriesAsync(new LogQuery(LogPeriod.LastHour), "s=1;i=a");

    _executor.Commands.Single().Should().Contain("--after-cursor='s=1;i=a'").And.NotContain("--since");
  }
}
