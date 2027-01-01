using FluentAssertions;
using LinuxCommanderEx.Core.Features.Network;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class NetworkServiceTests
{
  private FakeExecutor _executor = null!;
  private NetworkService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new NetworkService(_executor, NullLogger<NetworkService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetStateAsync_ParsesAllParts()
  {
    _executor.Returns("ip -j", """
      @@addresses
      [{"ifname":"eth0","operstate":"UP","mtu":1500,"address":"00:11:22:33:44:55","addr_info":[{"family":"inet","local":"10.0.0.2","prefixlen":24},{"family":"inet6","local":"fe80::1","prefixlen":64}],"stats64":{"rx":{"bytes":5000000000},"tx":{"bytes":7}}},{}]
      @@routes4
      [{"dst":"default","gateway":"10.0.0.1","dev":"eth0","protocol":"dhcp","metric":100},{"dst":"10.9.0.0/16","nexthops":[{"gateway":"10.0.0.3","dev":"eth0"},{"gateway":"10.0.0.4","dev":"eth0"}]}]
      @@routes6
      @@ports
      tcp   LISTEN 0      128          0.0.0.0:22        0.0.0.0:*    users:(("sshd",pid=812,fd=3),("systemd",pid=1,fd=99))
      tcp   LISTEN 0      128             [::]:22           [::]:*    users:(("sshd",pid=812,fd=4))
      udp   UNCONN 0      0      127.0.0.53%lo:53        0.0.0.0:*
      @@resolvconf
      # comment
      nameserver 127.0.0.53
      search example.org lan
      @@resolvectl
      Global
      """);

    var state = await _service.GetStateAsync();

    state.Interfaces.Should().ContainSingle().Which.Should().BeEquivalentTo(
      new NetworkInterface("eth0", "UP", ["10.0.0.2/24"], ["fe80::1/64"], "00:11:22:33:44:55", 1500, 5000000000, 7));
    state.Routes.Should().Equal(
      new NetworkRoute("default", "10.0.0.1", "eth0", "", "dhcp", 100, false),
      new NetworkRoute("10.9.0.0/16", "10.0.0.3, 10.0.0.4", "eth0", "", "", 0, false));
    state.Ports.Should().Equal(
      new OpenPort("tcp", "*", 22, "sshd", 812), new OpenPort("tcp", "*", 22, "systemd", 1),
      new OpenPort("tcp", "* (IPv6)", 22, "sshd", 812), new OpenPort("udp", "127.0.0.53", 53, "", null));
    state.Ports[^1].IsLocalOnly.Should().BeTrue();
    state.Dns.Servers.Should().Equal("127.0.0.53");
    state.Dns.SearchDomains.Should().Equal("example.org", "lan");
  }

  [TestCase("-f")]
  [TestCase("a b")]
  [TestCase("$(id)")]
  [TestCase("a;b")]
  [TestCase("a\n")]
  [TestCase("")]
  public async Task PingAndLookup_InvalidHost_Throws(string host)
  {
    await FluentActions.Awaiting(() => _service.PingAsync(host)).Should().ThrowAsync<ArgumentException>();
    await FluentActions.Awaiting(() => _service.LookupAsync(host)).Should().ThrowAsync<ArgumentException>();
    _executor.Commands.Should().BeEmpty();
  }

  [TestCase("example.org")]
  [TestCase("fe80::1%eth0")]
  [TestCase("10.0.0.1")]
  public void ValidateHost_Valid(string host) => NetworkService.ValidateHost(host).Should().BeNull();

  [Test]
  public async Task LookupAsync_ReturnsEachAddressOnce()
  {
    _executor.Returns("getent ahosts", "10.0.0.1  STREAM example.org\n10.0.0.1  DGRAM\nfe80::1  STREAM\n");

    (await _service.LookupAsync("example.org")).Should().Be("10.0.0.1\nfe80::1");
  }
}
