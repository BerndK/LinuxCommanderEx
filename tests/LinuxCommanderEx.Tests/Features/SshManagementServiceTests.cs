using System.Text;
using LinuxCommanderEx.Core.Features.SshManagement;
using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class SshManagementServiceTests
{
  private FakeExecutor _executor = null!;
  private FakeTester _tester = null!;
  private SshManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _tester = new FakeTester();
    _service = new SshManagementService(_executor, new UserManagementService(_executor, NullLogger<UserManagementService>.Instance),
      _tester, NullLogger<SshManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetStateAsync_ReadsEffectiveValuesAndIncludes()
  {
    _executor
      .Returns("sshd -T", "bob\nport 22\nport 2222\nallowusers bob\nallowusers eve\npermitrootlogin without-password\n")
      .Returns("for f in", "/etc/ssh/sshd_config.d/a.conf\n")
      .Returns("a.conf", Encode("PermitRootLogin prohibit-password\n"))
      .Returns("sshd_config", Encode("Include sshd_config.d/*.conf\nPort 22\nPort 2222\n"));

    var state = await _service.GetStateAsync();
    var settings = SshdSettings.GetSettings(state, false).ToDictionary(s => s.Info.Keyword);

    Assert.That(state.CurrentUser, Is.EqualTo("bob"));
    Assert.That((settings["Port"].Value, settings["Port"].DefinedIn), Is.EqualTo(("22 2222", "sshd_config:2")));
    Assert.That((settings["PermitRootLogin"].Value, settings["PermitRootLogin"].DefinedIn), Is.EqualTo(("prohibit-password", "a.conf:1")));
    Assert.That(settings["AllowUsers"].Value, Is.EqualTo("bob eve"));
  }

  [Test]
  public void GetStateAsync_IncludeWithCommand_Throws()
  {
    _executor.Returns("sshd -T", "bob\n").Returns("sshd_config", Encode("Include /etc/$(reboot)\n"));
    Assert.ThrowsAsync<InvalidOperationException>(() => _service.GetStateAsync());
    Assert.That(_executor.Commands, Has.None.Contains("reboot"));
  }

  [Test]
  public async Task GetConnectionsAsync_CombinesProcessesAndSockets()
  {
    _executor.Returns("ps -eo", """
      10.0.0.5 50000 10.0.0.1 22
        1     0 Mon Jan  5 09:00:00 2026 /sbin/init
       10     1 Mon Jan  5 10:00:00 2026 sshd: /usr/sbin/sshd -D [listener] 0 of 10-100 startups
       20    10 Mon Jan  5 11:00:00 2026 sshd-session: bob [priv]
       21    20 Mon Jan  5 11:00:01 2026 sshd-session: bob@pts/0,pts/1
       22    21 Mon Jan  5 11:00:01 2026 -bash
       30    10 Mon Jan  5 12:00:00 2026 sshd: root@notty
       40    10 Mon Jan  5 13:00:00 2026 sshd: unknown [priv]
       41    40 Mon Jan  5 13:00:00 2026 sshd: unknown [net]
      ---
      0 0 10.0.0.1:22 10.0.0.5:50000 users:(("sshd-session",pid=21,fd=7),("sshd-session",pid=20,fd=7))
      0 0 127.0.0.1:40000 127.0.0.1:80 users:(("sshd",pid=30,fd=11))
      0 0 [::ffff:10.0.0.1]:22 [::ffff:10.0.0.6]:50001 users:(("sshd",pid=30,fd=4))
      0 0 10.0.0.1:22 10.0.0.7:50002
      """);

    var connections = await _service.GetConnectionsAsync();

    Assert.That(connections.Select(c => (c.Pid, c.User, c.ClientAddress, c.ClientPort, c.Terminals, c.IsOwn)), Is.EqualTo(new[]
    {
      (40, "", "", 0, "", false),
      (20, "bob", "10.0.0.5", 50000, "pts/0,pts/1", true),
      (30, "root", "10.0.0.6", 50001, "notty", false),
    }));
    Assert.That(connections[1].Since, Is.EqualTo("Mon Jan 5 11:00:00 2026"));
  }

  [Test]
  public async Task ApplyAsync_StartsRollbackBeforeWriting_AndChecksBeforeActivating()
  {
    await _service.ApplyAsync([new FileChange("/etc/ssh/sshd_config", "old", "new")]);

    var command = _executor.Commands.Single();
    var steps = new[] { "changed in the meantime", "touch \"$d/pending\"", "systemd-run", ".lxc-bak", "sshd -t;", "sh \"$d/activate.sh\"" };
    Assert.That(steps.Select(s => command.IndexOf(s, StringComparison.Ordinal)), Is.Ordered.And.None.Negative);
    Assert.That(_executor.Inputs.Single()!.Split(' ')[2].Trim(), Is.EqualTo(Encode("new")));
  }

  [Test]
  public async Task KeepAsync_ChangesPortOnlyIfKept()
  {
    var change = new PendingSshdChange("1", DateTime.UtcNow);
    await _service.KeepAsync(change, 2222);
    Assert.That(_tester.Port, Is.EqualTo(2222));

    _tester.Port = null;
    var executor = new FakeExecutor().Fails("pending", "The time was over.");
    var service = new SshManagementService(executor, null!, _tester, NullLogger<SshManagementService>.Instance);
    Assert.ThrowsAsync<CommandException>(() => service.KeepAsync(change, 2222));
    Assert.That(_tester.Port, Is.Null);
  }

  [Test]
  public async Task SaveKeysAsync_WritesHomeFilesAsTheUser()
  {
    var bob = new SshUser(new UserAccount { Username = "bob", Uid = 1000, HomeDirectory = "/home/bob" }, [], SshAccess.Allowed, "", 0);
    await _service.SaveKeysAsync(bob, new FileChange("/home/bob/.ssh/authorized_keys", "", "key"));
    await _service.SaveKeysAsync(bob, new FileChange("/etc/ssh/keys/bob", "", "key"));

    Assert.That(_executor.Commands[0], Does.Contain("$s su -s /bin/sh -c"));
    Assert.That(_executor.Commands[1], Does.Contain("$s sh -c").And.Not.Contain("su -s"));
  }

  [Test]
  public void GetWarnings_ReportsLockOut()
  {
    var config = new SshdConfig(new Dictionary<string, string> { [SshdConfig.MainPath] = "" }, new Dictionary<string, IReadOnlyList<string>>());
    var state = new SshdState(config, Array.Empty<string>().ToLookup(x => x), "bob", true);
    var bob = new SshUser(new UserAccount { Username = "bob", Uid = 1000 }, [], SshAccess.Allowed, "no restriction", 0);

    var warnings = SshdSettings.GetWarnings(state, [bob], new Dictionary<string, string>
      { ["PasswordAuthentication"] = "no", ["AllowUsers"] = "eve", ["Port"] = "2222" });

    Assert.That(warnings, Has.Some.Contains("no user has a key").And.Some.Contains("connected as 'bob'").And.Some.Contains("firewall"));
  }

  private static string Encode(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

  private class FakeTester : IConnectionTester
  {
    public bool IsRemote => false;
    public int? Port { get; set; }
    public Task<string?> TestAsync(int? port, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    public void ChangePort(int port) => Port = port;
  }
}
