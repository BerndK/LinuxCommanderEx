using System.Text;
using LinuxCommanderEx.Core.Features.SambaManagement;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class SambaManagementServiceTests
{
  private FakeExecutor _executor = null!;
  private SambaManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new SambaManagementService(_executor, NullLogger<SambaManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetStateAsync_NotInstalled() =>
    Assert.That((await _service.GetStateAsync()).IsInstalled, Is.False);

  [Test]
  public async Task GetStateAsync_CombinesFileAndEffectiveConfiguration()
  {
    _executor
      .Returns("smbd -b", "/etc/samba/smb.conf\n=== lcx ===\n[global]\n\tworkgroup = WG\n[data]\n\tpath = /d\n[included]\n\tpath = /i\n=== lcx ===\n[global]\n\tworkgroup = WG\n\tlog level = 0\n")
      .Returns("base64", Convert.ToBase64String(Encoding.UTF8.GetBytes("[global]\nworkgroup = WG\n[data]\npath = /d\n")));

    var state = await _service.GetStateAsync();

    Assert.That(state.Shares.Select(s => (s.Name, s.Path, s.IsEditable)), Is.EqualTo(new[] { ("data", "/d", true), ("included", "/i", false) }));
    var settings = SambaSettings.GetSettings(state, false).ToDictionary(s => s.Info.Name);
    Assert.That((settings["workgroup"].Value, settings["workgroup"].IsDefined), Is.EqualTo(("WG", true)));
    Assert.That((settings["log level"].Value, settings["log level"].IsDefined), Is.EqualTo(("0", false)));
  }

  [Test]
  public async Task CheckAsync_ReportsOnlyNewProblems()
  {
    var results = new Queue<string>(["Load smb config files\nUnknown parameter encountered: \"a\"\n", "Unknown parameter encountered: \"a\"\nUnknown parameter encountered: \"b\"\n"]);
    var service = new SambaManagementService(new QueueExecutor(results), NullLogger<SambaManagementService>.Instance);
    Assert.That(await service.CheckAsync(new FileChange("x", "1", "2")), Is.EqualTo(new[] { "Unknown parameter encountered: \"b\"" }));
  }

  [Test]
  public void SaveAsync_InvalidConfiguration_DeletesNewFolder()
  {
    _executor.Returns("mkdir", "/srv/new\n").Fails("testparm", "bad file");
    Assert.ThrowsAsync<CommandException>(() => _service.SaveAsync(new FileChange("/etc/samba/smb.conf", "", "x"),
      ("/srv/new", new FolderPermissions("root", "users", "2770"))));
    Assert.That(_executor.Commands[^1], Does.Contain("rmdir -- '/srv/new'"));
  }

  [Test]
  public async Task GetUsersAsync_ParsesFlags()
  {
    _executor.Returns("pdbedit", "---------------\nUnix username:        eve\nAccount Flags:        [DU         ]\nFull Name:            Eve E\nPassword last set:    Mon, 05 Jan 2026 10:00:00 CET\n---------------\nUnix username:        bob\nAccount Flags:        [NU         ]\nFull Name:            \n");
    Assert.That(await _service.GetUsersAsync(), Is.EqualTo(new[]
    {
      new SambaUser { Name = "bob", IsEnabled = true, IsPasswordEmpty = true },
      new SambaUser { Name = "eve", FullName = "Eve E", PasswordLastSet = "Mon, 05 Jan 2026 10:00:00 CET" },
    }));
  }

  [Test]
  public async Task SetPasswordAsync_PassesPasswordOnlyAsInput()
  {
    await _service.SetPasswordAsync("bob", "s3cret");
    Assert.That(_executor.Inputs.Single(), Is.EqualTo("s3cret\ns3cret\n"));
    Assert.That(_executor.Commands.Single(), Does.Contain("smbpasswd -s -a 'bob'").And.Not.Contain("s3cret"));
    Assert.ThrowsAsync<ArgumentException>(() => _service.SetPasswordAsync("-x", "a"));
  }

  [Test]
  public async Task GetConnectionsAsync_ParsesJson()
  {
    _executor.Returns("smbstatus", """
      {"sessions": {"1": {"server_id": {"pid": "42"}, "username": "bob", "remote_machine": "10.0.0.5", "session_dialect": "SMB3_11", "encryption": {"cipher": "-"}}},
       "tcons": {"5": {"service": "data", "server_id": {"pid": "42"}}, "6": {"service": "IPC$", "server_id": {"pid": "42"}}},
       "open_files": {"/srv/data/a.txt": {"service_path": "/srv/data", "filename": "a.txt",
         "opens": {"42/7": {"server_id": {"pid": "42"}, "access_mask": {"text": "RW"}, "opened_at": "2026-01-05T10:00:00"}}}}}
      """);
    AssertConnections(await _service.GetConnectionsAsync(), "RW");
  }

  [Test]
  public async Task GetConnectionsAsync_ParsesTextOfOldVersions()
  {
    _executor.Returns("smbstatus", """

      Samba version 4.13.13-Debian
      PID     Username     Group        Machine                                   Protocol Version  Encryption           Signing
      ----------------------------------------------------------------------------------------------------------------------------------------
      42      bob          Domain Users 10.0.0.5 (ipv4:10.0.0.5:50000)            SMB3_11           -                    partial(AES-128-CMAC)
      === lcx ===

      Service      pid     Machine       Connected at                     Encryption   Signing
      ---------------------------------------------------------------------------------------------
      data         42      10.0.0.5      Mon Jan  5 10:00:00 2026 CET     -            -
      IPC$         42      10.0.0.5      Mon Jan  5 10:00:00 2026 CET     -            -
      === lcx ===

      Locked files:
      Pid          User(ID)   DenyMode   Access      R/W        Oplock           SharePath   Name   Time
      --------------------------------------------------------------------------------------------------
      42           1000       DENY_NONE  0x120089    RDWR       LEASE(RWH)       /srv/data   a.txt   Mon Jan  5 10:00:00 2026
      """);
    AssertConnections(await _service.GetConnectionsAsync(), "RDWR");
  }

  private static void AssertConnections(SambaConnections connections, string access)
  {
    var session = connections.Sessions.Single();
    Assert.That((session.Pid, session.User, session.Client, session.Protocol, string.Join(',', session.Shares)), Is.EqualTo((42, "bob", "10.0.0.5", "SMB3_11", "data,IPC$")));
    var file = connections.OpenFiles.Single();
    Assert.That((file.Pid, file.User, file.Path, file.Access), Is.EqualTo((42, "bob", "/srv/data/a.txt", access)));
  }

  private class QueueExecutor(Queue<string> outputs) : CommandExecutorBase(NullLogger.Instance)
  {
    protected override Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken) =>
      Task.FromResult(new CommandResult { StandardOutput = outputs.Dequeue() });
  }
}
