using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class HostNamesTests
{
  [TestCase("server", true)]
  [TestCase("server.fritz.box", false)]
  [TestCase("192.168.1.10", false)]
  [TestCase("fe80::1", false)]
  [TestCase("localhost", false)]
  [TestCase("", false)]
  public void IsShortName_DetectsMissingDomain(string host, bool expected) =>
    HostNames.IsShortName(host).Should().Be(expected);

  [Test]
  public async Task FindFullNameAsync_ReturnsNameWithDomain() =>
    (await Find("server", ("server", "server.fritz.box", "10.0.0.5"), ("server.fritz.box", "server.fritz.box", "10.0.0.5")))
      .Should().Be("server.fritz.box");

  [Test]
  public async Task FindFullNameAsync_NoDomain_ReturnsNull() =>
    (await Find("server", ("server", "server", "10.0.0.5"))).Should().BeNull();

  [Test]
  public async Task FindFullNameAsync_Alias_ReturnsNull() =>
    (await Find("www", ("www", "server.fritz.box", "10.0.0.5"), ("server.fritz.box", "server.fritz.box", "10.0.0.5")))
      .Should().BeNull();

  [Test]
  public async Task FindFullNameAsync_OtherAddress_ReturnsNull() =>
    (await Find("server", ("server", "server.fritz.box", "10.0.0.5"), ("server.fritz.box", "server.fritz.box", "10.0.0.6")))
      .Should().BeNull();

  [Test]
  public async Task FindFullNameAsync_UnknownHost_ReturnsNull() => (await Find("server")).Should().BeNull();

  private static Task<string?> Find(string host, params (string Name, string HostName, string Address)[] entries) =>
    HostNames.FindFullNameAsync(host, (name, _) =>
    {
      var entry = entries.FirstOrDefault(e => e.Name == name);
      return entry.Name is null
        ? Task.FromException<IPHostEntry>(new SocketException((int)SocketError.HostNotFound))
        : Task.FromResult(new IPHostEntry { HostName = entry.HostName, AddressList = [IPAddress.Parse(entry.Address)] });
    });
}
