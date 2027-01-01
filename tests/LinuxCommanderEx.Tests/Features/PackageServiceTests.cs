using System.Text;
using FluentAssertions;
using LinuxCommanderEx.Core.Features.Packages;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class PackageServiceTests
{
  private FakeExecutor _executor = null!;
  private PackageService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new PackageService(_executor, NullLogger<PackageService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetUpdatesAsync_Apt_ReturnsSecurityFirst()
  {
    UseManager("apt-get").Returns("dist-upgrade", """
      NOTE: This is only a simulation!
      Inst base-files [12ubuntu4.6] (12ubuntu4.7 Ubuntu:22.04/jammy-updates [amd64])
      Inst openssl [3.0.2-0ubuntu1.10] (3.0.2-0ubuntu1.18 Ubuntu:22.04/jammy-updates, Ubuntu:22.04/jammy-security [amd64]) []
      Inst linux-image-new (5.15.0.100 Debian-Security:12/stable-security [amd64])
      Conf base-files (12ubuntu4.7 Ubuntu:22.04/jammy-updates [amd64])
      """);

    var result = await _service.GetUpdatesAsync();

    result.KnowsSecurity.Should().BeTrue();
    result.Updates.Should().Equal(
      new PackageUpdate("linux-image-new", "", "5.15.0.100", "Debian-Security:12/stable-security", true),
      new PackageUpdate("openssl", "3.0.2-0ubuntu1.10", "3.0.2-0ubuntu1.18", "Ubuntu:22.04/jammy-updates, Ubuntu:22.04/jammy-security", true),
      new PackageUpdate("base-files", "12ubuntu4.6", "12ubuntu4.7", "Ubuntu:22.04/jammy-updates", false));
  }

  [Test]
  public async Task GetUpdatesAsync_Dnf_CombinesVersionsAndSecurity()
  {
    UseManager("dnf").Returns("repoquery --upgrades", """
      @@updates
      bash|x86_64|5.2.26-3.fc40|updates
      bind-utils|x86_64|32:9.18.28-2.fc40|updates
      @@security
      FEDORA-2024-1 Moderate/Sec. bind-utils-32:9.18.28-2.fc40.x86_64
      @@installed
      bash.x86_64|5.2.15-1.fc40
      bind-utils.x86_64|9.18.20-1.fc40
      """);

    (await _service.GetUpdatesAsync()).Updates.Should().Equal(
      new PackageUpdate("bind-utils", "9.18.20-1.fc40", "9.18.28-2.fc40", "updates", true),
      new PackageUpdate("bash", "5.2.15-1.fc40", "5.2.26-3.fc40", "updates", false));
  }

  [Test]
  public async Task GetUpdatesAsync_Zypper_ParsesXml()
  {
    UseManager("zypper").Returns("list-updates", """
      <?xml version='1.0'?>
      <stream>
      <message type="info">Loading repository data...</message>
      <update-status version="0.6"><update-list>
      <update kind="package" name="curl" edition="8.6.0-1" edition-old="8.0.1-1" arch="x86_64"><source url="http://x" alias="repo-update"/></update>
      <update kind="patch" name="other" edition="1" arch="noarch"/>
      </update-list></update-status>
      </stream>
      """);

    var result = await _service.GetUpdatesAsync();

    result.KnowsSecurity.Should().BeFalse();
    result.Updates.Should().Equal(new PackageUpdate("curl", "8.0.1-1", "8.6.0-1", "repo-update", false));
  }

  [Test]
  public async Task GetUpdatesAsync_Pacman_ParsesVersions()
  {
    UseManager("pacman").Returns("checkupdates", "linux 6.9.1-1 -> 6.9.2-1\nbash 5.2.1-1 -> 5.2.2-1 [ignored]\n");

    (await _service.GetUpdatesAsync()).Updates.Should().Equal(
      new PackageUpdate("bash", "5.2.1-1", "5.2.2-1", "", false), new PackageUpdate("linux", "6.9.1-1", "6.9.2-1", "", false));
    (await _service.CanUpdateSingleAsync()).Should().BeFalse();
  }

  [Test]
  public async Task GetInstalledAsync_Apt_IgnoresRemovedPackages()
  {
    UseManager("apt-get").Returns("dpkg-query", "ii |bash|5.1|1800|GNU shell | with pipe\nrc |old|1.0|10|removed\nhi |kernel|5|1|held\n");

    (await _service.GetInstalledAsync()).Should().Equal(
      new Package("bash", "5.1", "GNU shell | with pipe", 1800 * 1024, true), new Package("kernel", "5", "held", 1024, true));
  }

  [Test]
  public async Task SearchAsync_Pacman_MarksInstalledAndPrefersNames()
  {
    UseManager("pacman")
      .Returns("pacman -Ss", "extra/aaa 1-1\n    Uses vim\nextra/vim 9-1 (group) [installed: 8-1]\n    Editor\n")
      .Returns("pacman -Q", "vim 8-1\n");

    (await _service.SearchAsync("vim")).Should().Equal(
      new Package("vim", "8-1", "Editor", null, true), new Package("aaa", "1-1", "Uses vim", null, false));
  }

  [Test]
  public async Task SearchAsync_Zypper_ParsesXml()
  {
    UseManager("zypper")
      .Returns("search", "<stream><search-result><solvable-list><solvable status=\"not-installed\" name=\"vim\" summary=\"Editor\" kind=\"package\"/></solvable-list></search-result></stream>");

    (await _service.SearchAsync("vim")).Should().Equal(new Package("vim", "", "Editor", null, false));
  }

  [TestCase("apt-get", "apt-cache search -- '\\$\\(id\\);' '-x'")]
  [TestCase("dnf", "'*$(id); -x*'")]
  [TestCase("zypper", "-- '$(id); -x'")]
  [TestCase("pacman", "-- '\\$\\(id\\);\\ -x'")]
  public async Task SearchAsync_QuotesText(string tool, string expected)
  {
    UseManager(tool);

    await _service.SearchAsync("$(id); -x");

    _executor.Commands.Should().Contain(c => c.Contains(expected));
  }

  [Test]
  public async Task GetRestartStateAsync_ParsesServices()
  {
    UseManager("apt-get").Returns("needrestart", "@@reboot\nyes\n@@services\nssh.service\ncron\nssh.service\nsome message\n");

    var state = await _service.GetRestartStateAsync();

    state.IsRebootRequired.Should().BeTrue();
    state.Services.Should().Equal("cron.service", "ssh.service");
  }

  [TestCase("-y")]
  [TestCase("a b")]
  [TestCase("a;reboot")]
  [TestCase("$(id)")]
  [TestCase("a\nb")]
  [TestCase("")]
  public async Task StartAsync_InvalidName_Throws(string name)
  {
    UseManager("apt-get");

    await FluentActions.Awaiting(() => _service.StartAsync(PackageAction.Install, [name])).Should().ThrowAsync<ArgumentException>();
    await FluentActions.Awaiting(() => _service.PreviewAsync(PackageAction.Install, [name])).Should().ThrowAsync<ArgumentException>();
    _executor.Commands.Should().OnlyContain(c => c.Contains("command -v $t"));
  }

  [TestCase("apt-get", PackageAction.Remove, "remove -- 'vim'")]
  [TestCase("apt-get", PackageAction.UpdateSecurity, "install --only-upgrade -- 'vim'")]
  [TestCase("dnf", PackageAction.UpdateSecurity, "dnf -y upgrade --security")]
  [TestCase("zypper", PackageAction.UpdateSecurity, "patch --category security")]
  [TestCase("pacman", PackageAction.UpdateAll, "pacman -Syu --noconfirm")]
  public async Task StartAsync_RunsCommandInBackground(string tool, PackageAction action, string expected)
  {
    UseManager(tool).Returns("nohup", "/tmp/lcx-job.abc123\n");

    var job = await _service.StartAsync(action, ["vim"]);

    job.Folder.Should().Be("/tmp/lcx-job.abc123");
    GetJobScript().Should().Contain(expected);
  }

  [Test]
  public async Task PreviewAsync_DoesNotChangeAnything()
  {
    UseManager("apt-get").Returns("apt-get -s", "Remv vim");

    (await _service.PreviewAsync(PackageAction.Remove, ["vim"])).Should().Be("Remv vim");
    _executor.Commands[^1].Should().Contain("apt-get -s").And.NotContain("apt-get -y");
  }

  [Test]
  public async Task UnknownPackageManager_Throws() =>
    await FluentActions.Awaiting(() => _service.GetUpdatesAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*no supported package manager*");

  private FakeExecutor UseManager(string tool) => _executor.Returns("command -v $t", $"{tool}\n");

  // The script is the last line of the input. The first ones may contain the password for sudo.
  private string GetJobScript() => Encoding.UTF8.GetString(Convert.FromBase64String(_executor.Inputs[^1]!.Trim().Split('\n')[^1]));
}
