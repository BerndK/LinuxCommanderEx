using System.Text;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tests.Features;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class ConfigFileStoreTests
{
  private FakeExecutor _executor = null!;

  [SetUp]
  public void SetUp() => _executor = new FakeExecutor();

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task ReadAsync_DecodesContent()
  {
    _executor.Returns("base64", Convert.ToBase64String(Encoding.UTF8.GetBytes("a = ü\n")) + "\n");
    Assert.That(await new ConfigFileStore(_executor).ReadAsync("/etc/x"), Is.EqualTo("a = ü\n"));
  }

  [Test]
  public void ReadAsync_OtherEncoding_Throws()
  {
    _executor.Returns("base64", Convert.ToBase64String([0xFC]));
    Assert.ThrowsAsync<InvalidOperationException>(() => new ConfigFileStore(_executor).ReadAsync("/etc/latin1"));
  }

  [Test]
  public async Task WriteAsync_ChecksBeforeReplacing_AndPassesContentOnlyAsInput()
  {
    await new ConfigFileStore(_executor).WriteAsync(new FileChange("/etc/x", "old", "secret"), "mycheck");

    var command = _executor.Commands[^1];
    Assert.That(_executor.Inputs[^1], Is.EqualTo(Convert.ToBase64String("secret"u8) + "\n"));
    Assert.That(command, Does.Contain(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("old"u8))));
    Assert.That(new[] { "changed in the meantime", "mycheck", "cp -p", "tee" }.Select(text => command.IndexOf(text, StringComparison.Ordinal)), Is.Ordered.And.None.Negative);
  }

  [TestCase("root", "root", "755", true)]
  [TestCase("www-data", "DOM\\users", "2770", true)]
  [TestCase("root", "root", "9", false)]
  [TestCase("a b", "root", "755", false)]
  public void ValidatePermissions(string owner, string group, string mode, bool isValid) =>
    Assert.That(FolderService.Validate(new FolderPermissions(owner, group, mode)) is null, Is.EqualTo(isValid));

  [Test]
  public async Task GetFolderAsync_ParsesPermissions()
  {
    _executor.Returns("stat", "directory|bob|users|750|drwxr-x---\nfilled\nuser::rwx\n");
    var folder = await new FolderService(_executor).GetAsync("/mnt/x");

    Assert.That(folder.Permissions, Is.EqualTo(new FolderPermissions("bob", "users", "750")));
    Assert.That((folder.Exists, folder.IsDirectory, folder.IsEmpty, folder.Acl), Is.EqualTo((true, true, false, "user::rwx")));
  }

  [Test]
  public async Task GetFolderAsync_Missing() =>
    Assert.That((await new FolderService(_executor).GetAsync("/mnt/x")).Exists, Is.False);
}
