using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class CommandExecutorProviderTests
{
  private ServiceProvider _services = null!;
  private CommandExecutorProvider _provider = null!;

  [SetUp]
  public void Setup()
  {
    _services = new ServiceCollection().AddLogging()
      .AddSingleton(HostKeyTests.CreateVerifier(new TestConfirmation(true))).BuildServiceProvider();
    _provider = new CommandExecutorProvider(_services);
  }

  [TearDown]
  public void TearDown()
  {
    _provider.Dispose();
    _services.Dispose();
  }

  [Test]
  public void CurrentSystem_IsNullAtStart() => _provider.CurrentSystem.Should().BeNull();

  [Test]
  public void UseLocal_ShowsMachineName()
  {
    _provider.UseLocal();

    _provider.CurrentSystem.Should().Be(new ManagedSystem($"Local {Environment.MachineName}", null));
    _provider.CurrentSystem!.Color.Should().Be(HostColor.Local);
  }

  [Test]
  public void UseSsh_ShowsNameUserAndHost()
  {
    _provider.UseSsh(new RemoteSystemConfig { Name = "web1", Username = "root", Host = "10.0.0.5" });

    _provider.CurrentSystem.Should().Be(new ManagedSystem("web1 root@10.0.0.5", "10.0.0.5"));
    _provider.CurrentSystem!.Color.Should().Be(HostColor.FromHost("10.0.0.5"));
  }

  [Test]
  public async Task UseSshAsync_NotReachable_KeepsCurrentSystem()
  {
    _provider.UseLocal();
    var executor = _provider.Get;
    // A port that was free a moment ago refuses connections
    var listener = StartListener();
    var config = CreateConfig(listener);
    listener.Stop();

    var act = () => _provider.UseSshAsync(config);

    await act.Should().ThrowAsync<Exception>();
    _provider.CurrentSystem.Should().Be(ManagedSystem.Local);
    _provider.Get.Should().BeSameAs(executor);
    _provider.IsRemote.Should().BeFalse();
  }

  [Test]
  public async Task UseSshAsync_Cancelled_KeepsCurrentSystem()
  {
    _provider.UseLocal();
    // Accepts connections, but never answers
    var listener = StartListener();
    try
    {
      using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

      var act = () => _provider.UseSshAsync(CreateConfig(listener), cts.Token).WaitAsync(TimeSpan.FromSeconds(5));

      await act.Should().ThrowAsync<OperationCanceledException>();
      _provider.CurrentSystem.Should().Be(ManagedSystem.Local);
    }
    finally
    {
      listener.Stop();
    }
  }

  private static TcpListener StartListener()
  {
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    return listener;
  }

  private static RemoteSystemConfig CreateConfig(TcpListener listener) => new()
  {
    Host = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, Username = "test", Password = "test"
  };

  [Test]
  public void SystemChanged_IsRaisedWithTheNewSystem()
  {
    var systems = new List<ManagedSystem?>();
    _provider.SystemChanged += (_, _) => systems.Add(_provider.CurrentSystem);

    _provider.UseLocal();
    _provider.Clear();

    systems.Should().HaveCount(2);
    systems[0].Should().NotBeNull();
    systems[1].Should().BeNull();
  }
}
