using FluentAssertions;
using LinuxCommanderEx.Core.Features.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class ContainerServiceTests
{
  private static readonly ContainerEngine Docker = new("docker", false);
  private static readonly Container Web = new("abc", "web", "nginx", "running", "Up 3 hours", "");

  private FakeExecutor _executor = null!;
  private ContainerService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new ContainerService(_executor, NullLogger<ContainerService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetEnginesAsync_ReturnsUsableEngines()
  {
    _executor.Returns("command -v docker", "docker failed permission denied\npodman root\npodman user\n");

    (await _service.GetEnginesAsync()).Should().Equal(new ContainerEngine("podman", true), new ContainerEngine("podman", false));
  }

  [Test]
  public async Task GetEnginesAsync_OnlyFailed_ThrowsWithReason()
  {
    _executor.Returns("command -v docker", "docker failed Cannot connect to the daemon\n");

    await FluentActions.Awaiting(() => _service.GetEnginesAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Cannot connect to the daemon");
  }

  [Test]
  public async Task GetStateAsync_ParsesDockerAndOldPodman()
  {
    _executor.Returns("ps --all", """
      @@containers
      c1|old|alpine|Exited (0) 3 years ago|Exited (0) 3 years ago|
      c2|web|nginx:latest|running|Up 3 hours (healthy)|0.0.0.0:80->80/tcp, [::]:80->80/tcp
      c3|db|postgres|Up 2 days ago|Up 2 days ago|
      @@images
      sha256:1|nginx|latest|187MB|2 weeks ago
      sha256:2|<none>|<none>|10MB|3 months ago
      @@volumes
      data|local|/var/lib/docker/volumes/data/_data
      """);

    var state = await _service.GetStateAsync(Docker);

    state.Containers.Select(c => (c.Name, c.State, c.IsRunning)).Should().Equal(("db", "running", true), ("web", "running", true), ("old", "exited", false));
    state.Containers[1].Ports.Should().Be("0.0.0.0:80->80/tcp, [::]:80->80/tcp");
    state.Images.Select(i => i.Name).Should().Equal("nginx:latest", "");
    state.Volumes.Should().Equal(new ContainerVolume("data", "local", "/var/lib/docker/volumes/data/_data"));
  }

  [Test]
  public async Task GetUsageAsync_ParsesFields()
  {
    _executor.Returns("stats --no-stream", "web|0.50%|10MiB / 2GiB|0.5%|1kB / 2kB|0B / 0B\n--\n");

    (await _service.GetUsageAsync(Docker)).Should().Equal(new ContainerUsage("web", "0.50%", "10MiB / 2GiB", "0.5%", "1kB / 2kB", "0B / 0B"));
  }

  [Test]
  public async Task ChangeAsync_RemoveDoesNotKillRunningContainer()
  {
    await _service.ChangeAsync(new ContainerEngine("podman", true), Web, ContainerAction.Remove);

    _executor.Commands.Single().Should().Contain("$s podman rm -- 'abc'").And.NotContain("--force");
  }

  [Test]
  public async Task ChangeAsync_UnknownTool_Throws() =>
    await FluentActions.Awaiting(() => _service.ChangeAsync(new ContainerEngine("docker; reboot", false), Web, ContainerAction.Start)).Should().ThrowAsync<ArgumentException>();

  [Test]
  public async Task RemoveVolumeAsync_QuotesName()
  {
    await _service.RemoveVolumeAsync(Docker, new ContainerVolume("-f $(id)", "local", ""));

    _executor.Commands.Single().Should().Contain("volume rm -- '-f $(id)'");
  }

  [TestCase("--privileged")]
  [TestCase("a b")]
  [TestCase("a;b")]
  [TestCase("a\n")]
  public async Task PullImageAsync_InvalidName_Throws(string name) =>
    await FluentActions.Awaiting(() => _service.PullImageAsync(Docker, name)).Should().ThrowAsync<ArgumentException>();

  [Test]
  public void GetShellCommand_UsesSudoOnlyForRoot()
  {
    _service.GetShellCommand(Docker, Web).Should().StartWith("docker exec -it 'abc' sh -c ");
    _service.GetShellCommand(new ContainerEngine("podman", true), Web).Should().StartWith("sudo podman exec");
  }
}
