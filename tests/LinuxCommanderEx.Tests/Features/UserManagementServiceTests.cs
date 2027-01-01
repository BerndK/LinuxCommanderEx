using FluentAssertions;
using LinuxCommanderEx.Core.Features.UserManagement;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class UserManagementServiceTests
{
  private FakeExecutor _executor = null!;
  private UserManagementService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new UserManagementService(_executor, NullLogger<UserManagementService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetAllUsersAsync_ParsesUsersAndPasswordStates()
  {
    _executor
      .Returns("getent passwd", "bob:x:1001:1001:Bob B,,,:/home/bob:/bin/bash\nroot:x:0:0:root:/root:/bin/bash\ndaemon:x:1:1::/:\neve:x:1002:1002::/home/eve:/bin/sh\nnew:x:1003:1003::/home/new:/bin/sh\nldap:x:5000:5000::/home/ldap:/bin/sh\n")
      .Returns("/etc/shadow", "root:$6\nbob:!$\ndaemon:*\neve:\nnew:!\n");

    var users = await _service.GetAllUsersAsync();

    Assert.That(users.Select(u => (u.Username, u.Uid, u.PasswordState, u.IsSystemAccount)), Is.EqualTo(new[]
    {
      ("root", 0, PasswordState.Set, false),
      ("daemon", 1, PasswordState.None, true),
      ("bob", 1001, PasswordState.Locked, false),
      ("eve", 1002, PasswordState.Empty, false),
      ("new", 1003, PasswordState.None, false),
      ("ldap", 5000, PasswordState.Unknown, false),
    }));
    Assert.That(users[2].FullName, Is.EqualTo("Bob B,,,"));
  }

  [Test]
  public async Task ChangePasswordAsync_PassesPasswordOnlyAsInput()
  {
    await _service.ChangePasswordAsync("bob", "it's $ecret");

    Assert.That(_executor.Inputs.Single(), Is.EqualTo("bob:it's $ecret\n"));
    Assert.That(_executor.Commands.Single(), Does.Contain("$s chpasswd").And.Not.Contain("ecret"));
  }

  [TestCase("")]
  [TestCase("a\nroot:b")]
  public void ChangePasswordAsync_InvalidPassword_Throws(string password)
  {
    Assert.ThrowsAsync<ArgumentException>(() => _service.ChangePasswordAsync("bob", password));
    Assert.That(_executor.Commands, Is.Empty);
  }

  [Test]
  public async Task CreateUserAsync_QuotesAllValues()
  {
    await _service.CreateUserAsync("bob", new UserSettings("A 'B'", "/bin/sh; reboot", ["adm", "sudo"]));

    // The fake executor undoes one level of quoting
    Assert.That(_executor.Commands.Single(), Does.Contain("$s useradd -m -c 'A ").And.Contain("-s '/bin/sh; reboot' -G 'adm,sudo' -- 'bob'"));
  }

  [TestCase("")]
  [TestCase("-r")]
  [TestCase("x; reboot")]
  [TestCase("$(reboot)")]
  [TestCase("a\nroot")]
  [TestCase("a\n")]
  [TestCase("a:b")]
  public async Task CreateAsync_InvalidName_Throws(string name)
  {
    var createUser = () => _service.CreateUserAsync(name, new UserSettings("", "", []), "secret");
    var createGroup = () => _service.CreateGroupAsync(name);

    await createUser.Should().ThrowAsync<ArgumentException>();
    await createGroup.Should().ThrowAsync<ArgumentException>();
    _executor.Commands.Should().BeEmpty();
  }

  [TestCase("")]
  [TestCase("root:x\nbob")]
  [TestCase("root:x")]
  [TestCase("a\nroot")]
  public async Task ChangePasswordAsync_InvalidUser_Throws(string username)
  {
    var change = () => _service.ChangePasswordAsync(username, "secret");

    await change.Should().ThrowAsync<ArgumentException>();
    _executor.Commands.Should().BeEmpty();
  }

  [Test]
  public async Task DeleteUserAsync_QuotesUnusualName()
  {
    // Such a user may exist, so it must be possible to delete it
    await _service.DeleteUserAsync("x; reboot");

    _executor.Commands.Single().Should().Contain("$s userdel -- 'x; reboot'");
  }

  [Test]
  public async Task UpdateUserAsync_WritesOnlyChanges()
  {
    var old = new UserSettings("Bob", "/bin/bash", ["adm", "sudo"]);

    await _service.UpdateUserAsync("bob", old, old with { Groups = ["sudo", "adm"] });
    Assert.That(_executor.Commands, Is.Empty);

    await _service.UpdateUserAsync("bob", old, old with { Groups = [] });
    Assert.That(_executor.Commands.Single(), Does.Contain("$s usermod -G '' -- 'bob'"));
  }

  [Test]
  public async Task GetUserDetailsAsync_ParsesGroupsAndLastLogin()
  {
    _executor
      .Returns("id -nG", "bob adm sudo\n")
      .Returns("lastlog", "bob      pts/0    10.0.0.1   Mon Jan  5 10:00:00 +0100 2026\n");

    var details = await _service.GetUserDetailsAsync("bob");

    Assert.That(details.Groups, Is.EqualTo(new[] { "bob", "adm", "sudo" }));
    Assert.That(details.LastLogin, Is.EqualTo("pts/0 10.0.0.1 Mon Jan 5 10:00:00 +0100 2026"));
  }
}
