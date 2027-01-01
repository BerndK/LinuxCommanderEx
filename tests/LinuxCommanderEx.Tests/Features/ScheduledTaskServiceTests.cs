using System.Text;
using FluentAssertions;
using LinuxCommanderEx.Core.Features.ScheduledTasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class ScheduledTaskServiceTests
{
  private FakeExecutor _executor = null!;
  private ScheduledTaskService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new ScheduledTaskService(_executor, NullLogger<ScheduledTaskService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetTimersAsync_CombinesAllLists()
  {
    _executor.Returns("list-timers", """
      @@list
      Thu 2026-01-01 00:00:00 CET 5h left       Wed 2025-12-31 00:00:01 CET 18h ago      logrotate.timer logrotate.service
      Thu 2026-01-01 06:10:00 CET 11h           -                           -            apt-daily.timer apt-daily.service
      -                           -             Wed 2025-12-31 10:00:00 UTC 9h ago       boot.timer      boot.service
      @@units
      Id=logrotate.timer
      Description=Daily rotation of log files
      TimersCalendar={ OnCalendar=*-*-* 00:00:00 ; next_elapse=Thu 2026-01-01 00:00:00 CET }
      UnitFileState=enabled
      ActiveState=active
      Unit=logrotate.service

      Id=boot.timer
      TimersMonotonic={ OnBootUSec=15min ; next_elapse=0 }
      TimersMonotonic={ OnUnitActiveUSec=1d ; next_elapse=0 }
      UnitFileState=static
      ActiveState=active
      Unit=boot.service
      @@files
      logrotate.timer enabled enabled
      backup.timer disabled enabled
      template@.timer disabled enabled
      """);

    var timers = await _service.GetTimersAsync();

    timers.Should().Equal(
      new SystemdTimer("backup.timer", "", "", "", "", "disabled", false, ""),
      new SystemdTimer("boot.timer", "boot.service", "OnBootSec=15min, OnUnitActiveSec=1d", "", "Wed 2025-12-31 10:00:00 UTC", "static", true, ""),
      new SystemdTimer("logrotate.timer", "logrotate.service", "OnCalendar=*-*-* 00:00:00", "Thu 2026-01-01 00:00:00 CET", "Wed 2025-12-31 00:00:01 CET",
        "enabled", true, "Daily rotation of log files"));
    timers.Select(t => t.Calendar).Should().Equal(null, null, "*-*-* 00:00:00");
  }

  [Test]
  public async Task GetCronAsync_ReadsCrontabsAndFiles()
  {
    _executor.Returns("print_crontab", $"""
      @@me
      admin
      @@users
      root
      admin
      @@crontabs
      admin {Encode("# m h\nMAILTO=x\n*/5 * * * * /bin/a b\n@daily /bin/c\n")}
      @@files
      /etc/crontab {Encode("SHELL=/bin/sh\n17 *\t* * *\troot    cd / && run-parts /etc/cron.hourly\n")}
      """);

    var state = await _service.GetCronAsync();

    state.CurrentUser.Should().Be("admin");
    state.Users.Should().Equal("root", "admin");
    state.Jobs.Select(j => (j.File.DisplayName, j.LineIndex, j.Schedule, j.User, j.Command)).Should().Equal(
      ("crontab of admin", 2, "*/5 * * * *", "admin", "/bin/a b"),
      ("crontab of admin", 3, "@daily", "admin", "/bin/c"),
      ("/etc/crontab", 1, "17 * * * *", "root", "cd / && run-parts /etc/cron.hourly"));
  }

  [TestCase("$(id)")]
  [TestCase("daily; reboot")]
  [TestCase("daily\nx")]
  [TestCase("'")]
  public async Task CheckCalendarAsync_Hostile_Throws(string calendar)
  {
    await FluentActions.Awaiting(() => _service.CheckCalendarAsync(calendar)).Should().ThrowAsync<ArgumentException>();
    _executor.Commands.Should().BeEmpty();
  }

  [TestCase("../x", "daily", "root", "cmd")]
  [TestCase("-x", "daily", "root", "cmd")]
  [TestCase("x", "daily", "root\nExecStart=x", "cmd")]
  [TestCase("x", "daily", "root", "cmd\nUser=root")]
  [TestCase("x", "", "root", "cmd")]
  [TestCase("x", "daily", "root", " ")]
  public void ValidateTimer_InvalidValues(string name, string calendar, string user, string command) =>
    ScheduledTaskService.ValidateTimer(name, calendar, user, command).Should().NotBeNull();

  [Test]
  public async Task CreateTimerChangesAsync_EscapesCommandForSystemd()
  {
    var changes = await _service.CreateTimerChangesAsync("backup", "daily", "root", """echo 'a b' 100% $HOME \n""");

    changes.Select(c => c.Path).Should().Equal("/etc/systemd/system/backup.service", "/etc/systemd/system/backup.timer");
    changes[0].NewContent.Should().Contain("""ExecStart=/bin/sh -c 'echo \'a b\' 100%% $$HOME \\n'""").And.Contain("User=root\n");
    changes[1].NewContent.Should().Contain("OnCalendar=daily\n");
  }

  [Test]
  public async Task CreateTimerChangesAsync_ExistingUnit_Throws()
  {
    _executor.Returns("systemctl cat", "# /lib/systemd/system/cron.service");

    await FluentActions.Awaiting(() => _service.CreateTimerChangesAsync("cron", "daily", "root", "x"))
      .Should().ThrowAsync<InvalidOperationException>().WithMessage("*already*");
  }

  [Test]
  public async Task CreateScheduleChangeAsync_ReplacesOldSchedule()
  {
    var timer = new SystemdTimer("a.timer", "a.service", "OnBootSec=15min", "", "", "enabled", true, "");

    var change = await _service.CreateScheduleChangeAsync(timer, "weekly");

    change.Path.Should().Be("/etc/systemd/system/a.timer.d/linuxcommander-schedule.conf");
    change.NewContent.Should().Be("[Timer]\nOnCalendar=\nOnBootSec=\nOnCalendar=weekly\n");
  }

  [Test]
  public async Task SaveCronAsync_InvalidUser_Throws() =>
    await FluentActions.Awaiting(() => _service.SaveCronAsync(new CronFile("", "a;b", ""), "x")).Should().ThrowAsync<ArgumentException>();

  [TestCase("* * * * *", "every minute")]
  [TestCase("*/15 * * * *", "every 15 minutes")]
  [TestCase("5 * * * *", "every hour at minute 5")]
  [TestCase("0 3 * * *", "every day at 03:00")]
  [TestCase("30 8 * * 1-5", "Monday to Friday at 08:30")]
  [TestCase("0 0 * * 7", "every Sunday at 00:00")]
  [TestCase("0 4 1 * *", "on day 1 of every month at 04:00")]
  [TestCase("0 4 1 1,7 *", "0 4 1 1,7 *")]
  [TestCase("@reboot", "at boot")]
  public void Describe(string schedule, string expected) => CronSchedule.Describe(schedule).Should().Be(expected);

  [TestCase("* * * *")]
  [TestCase("60 * * * *")]
  [TestCase("* 24 * * *")]
  [TestCase("* * 0 * *")]
  [TestCase("*/0 * * * *")]
  [TestCase("5-1 * * * *")]
  [TestCase("mon * * * *")]
  [TestCase("@never")]
  public void ValidateSchedule_Invalid(string schedule) => CronSchedule.Validate(schedule).Should().NotBeNull();

  [Test]
  public void CrontabEditor_ChangesOnlyTheLineOfTheJob()
  {
    var file = new CronFile("", "admin", "# comment\n1 1 * * * a\n\n2 2 * * * b");
    var jobs = CrontabEditor.GetJobs(file).ToList();

    CrontabEditor.Replace(jobs[0], "@daily", "admin", "c").Should().Be("# comment\n@daily c\n\n2 2 * * * b");
    CrontabEditor.Delete(jobs[1]).Should().Be("# comment\n1 1 * * * a\n");
    CrontabEditor.Add(file, "@hourly", "admin", "d").Should().Be("# comment\n1 1 * * * a\n\n2 2 * * * b\n@hourly d\n");
  }

  [Test]
  public void CrontabEditor_SystemFile_ContainsUser() =>
    CrontabEditor.Add(new CronFile("/etc/cron.d/x", "", ""), "@daily", "www-data", "cmd").Should().Be("@daily www-data cmd\n");

  [TestCase("@daily", "root", "a\nb")]
  [TestCase("@daily", "a b", "cmd")]
  [TestCase("@daily\n* * * * *", "root", "cmd")]
  public void CrontabEditor_Validate_Invalid(string schedule, string user, string command) =>
    CrontabEditor.Validate(schedule, user, command).Should().NotBeNull();

  private static string Encode(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
}
