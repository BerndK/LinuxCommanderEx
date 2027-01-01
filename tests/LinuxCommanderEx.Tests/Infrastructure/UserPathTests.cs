using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class UserPathTests
{
  private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

  [TestCase("~/.ssh/id_rsa")]
  [TestCase("  ~/.ssh/id_rsa ")]
  [TestCase("~//.ssh/id_rsa")]
  public void Resolve_ReplacesTilde(string path) =>
    UserPath.Resolve(path).Should().Be(Path.Combine(UserProfile, ".ssh", "id_rsa"));

  [TestCase("~")]
  [TestCase("~/")]
  [TestCase("~\\")]
  public void Resolve_OnlyTilde_ReturnsUserProfile(string path) =>
    Path.TrimEndingDirectorySeparator(UserPath.Resolve(path)).Should().Be(UserProfile);

  [TestCase("id_rsa")]
  [TestCase("~other/id_rsa")]
  [TestCase("keys/~/id_rsa")]
  [TestCase("id_rsa~")]
  public void Resolve_KeepsTildeInOtherPlaces(string path) =>
    UserPath.Resolve(path).Should().Be(Path.GetFullPath(path));

  [Test]
  public void Resolve_KeepsAbsolutePath()
  {
    var path = Path.Combine(Path.GetTempPath(), "id_rsa");

    UserPath.Resolve(path).Should().Be(path);
  }

  [Test]
  public void Resolve_ReplacesEnvironmentVariables()
  {
    const string name = "LCEX_TEST_KEY_FOLDER";
    Environment.SetEnvironmentVariable(name, "~/keys");
    try
    {
      UserPath.Resolve($"%{name}%/id_rsa").Should().Be(Path.Combine(UserProfile, "keys", "id_rsa"));
    }
    finally
    {
      Environment.SetEnvironmentVariable(name, null);
    }
  }

  [Test]
  public async Task SshConnection_SearchesPrivateKeyInUserProfile()
  {
    // The folder does not exist, so the error shows which path was used, and no connection is opened
    var folder = $"lcex-missing-{Guid.NewGuid():N}";
    var config = new RemoteSystemConfig { Host = "127.0.0.1", Username = "test", PrivateKeyPath = $"~/{folder}/id_rsa" };
    using var executor = new SshCommandExecutor(NullLogger<SshCommandExecutor>.Instance, config,
      HostKeyTests.CreateVerifier(new TestConfirmation(true)));

    var act = () => executor.ConnectAsync(CancellationToken.None);

    (await act.Should().ThrowAsync<IOException>()).Which.Message
      .Should().Contain(Path.Combine(UserProfile, folder, "id_rsa"));
    config.PrivateKeyPath.Should().StartWith("~/", "the configuration must stay usable on other systems");
  }
}
