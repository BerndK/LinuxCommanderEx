using FluentAssertions;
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
  public async Task GetSettingsAsync_SortsKnownSettingsFirst()
  {
    _executor.Returns("get-config", "key,value\nALLOW_USERS,\"a,b\"\nNEW_SETTING,1\nTIMELINE_LIMIT_DAILY,7\nTIMELINE_CREATE,yes\nQGROUP,\n");

    var settings = await _service.GetSettingsAsync("root");

    _executor.Commands.Single().Should().Contain("$s snapper --csvout -c 'root' get-config");
    settings.Select(s => (s.Info.Name, s.Value)).Should().Equal(
      ("TIMELINE_CREATE", "yes"), ("TIMELINE_LIMIT_DAILY", "7"), ("QGROUP", ""), ("ALLOW_USERS", "a,b"), ("NEW_SETTING", "1"));
  }

  [Test]
  public async Task SetSettingAsync_QuotesValues()
  {
    await _service.SetSettingAsync("-a'b", "ALLOW_USERS", "x'; $(reboot)");

    // FakeExecutor undoes one level of quoting
    _executor.Commands.Single().Should().Contain("set-config 'ALLOW_USERS=x").And.Contain("; $(reboot)'");
  }

  [TestCase("-rf", "1")]
  [TestCase("", "1")]
  [TestCase("A B", "1")]
  [TestCase("ALLOW_USERS", "a\nTIMELINE_CREATE=\"no\"")]
  [TestCase("ALLOW_USERS", "a\"")]
  [TestCase("SUBVOLUME", "/home")]
  [TestCase("TIMELINE_CREATE", "maybe")]
  [TestCase("TIMELINE_MIN_AGE", "1h")]
  [TestCase("TIMELINE_LIMIT_DAILY", "-1")]
  [TestCase("TIMELINE_LIMIT_DAILY", "10-2")]
  [TestCase("TIMELINE_LIMIT_DAILY", "")]
  public async Task SetSettingAsync_RejectsInvalidInput(string name, string value)
  {
    await _service.Invoking(s => s.SetSettingAsync("root", name, value)).Should().ThrowAsync<ArgumentException>();

    _executor.Commands.Should().BeEmpty();
  }

  [TestCase("TIMELINE_LIMIT_DAILY", "10")]
  [TestCase("TIMELINE_LIMIT_DAILY", "2-10")]
  [TestCase("TIMELINE_MIN_AGE", "3600")]
  [TestCase("SPACE_LIMIT", "0.5")]
  [TestCase("QGROUP", "")]
  public async Task SetSettingAsync_AcceptsValidValues(string name, string value)
  {
    await _service.SetSettingAsync("root", name, value);

    _executor.Commands.Single().Should().Contain($"$s snapper -c 'root' set-config '{name}={value}'");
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
