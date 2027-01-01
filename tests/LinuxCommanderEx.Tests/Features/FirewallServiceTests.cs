using FluentAssertions;
using LinuxCommanderEx.Core.Features.Firewall;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class FirewallServiceTests
{
  private static readonly NewFirewallRule Rule = new("", FirewallAction.Allow, "80", "tcp", "", "");

  private FakeExecutor _executor = null!;
  private FirewallService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new FirewallService(_executor, new FakeTester(), NullLogger<FirewallService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [Test]
  public async Task GetStateAsync_Ufw()
  {
    _executor.Returns("echo Nftables", "Ufw\n").Returns("ufw show added", """
      @@status
      Status: active
      Logging: on (low)
      Default: deny (incoming), allow (outgoing), disabled (routed)
      @@rules
      Added user rules (see 'ufw status' for running firewall):
      ufw allow 22/tcp
      ufw allow OpenSSH
      ufw limit from 10.0.0.0/8 to any port 443 proto tcp comment 'web out'
      ufw deny out 25
      ufw route allow in on eth0 out on eth1
      """);

    var state = await _service.GetStateAsync();

    state.Should().BeEquivalentTo(new { Kind = FirewallKind.Ufw, IsActive = true, Policy = "deny (incoming), allow (outgoing), disabled (routed)" });
    state.Rules.Take(4).Select(r => (r.Action, r.Target, r.Source)).Should().Equal(
      ("allow", "22/tcp", ""), ("allow", "OpenSSH", ""), ("limit", "443 tcp", "10.0.0.0/8"), ("deny out", "25", ""));
    state.Rules[4].Action.Should().StartWith("route allow");
  }

  [Test]
  public async Task GetStateAsync_Firewalld()
  {
    _executor.Returns("echo Nftables", "Firewalld\n").Returns("get-default-zone", """
      @@default
      public
      @@zones
      zone home default
      service home ssh
      zone public DROP
      port public 8080/tcp
      rich public rule family="ipv4" source address="10.0.0.0/8" port port="5432" protocol="tcp" accept
      """);

    var state = await _service.GetStateAsync();

    state.Groups.Should().Equal("public", "home");
    state.Policy.Should().Be("home: default, public: DROP");
    state.Rules.Select(r => (r.Group, r.Action, r.Target, r.Source)).Should().Equal(
      ("home", "allow", "ssh", ""), ("public", "allow", "8080/tcp", ""), ("public", "allow", "5432", "10.0.0.0/8"));
  }

  [Test]
  public async Task GetStateAsync_Nftables()
  {
    _executor.Returns("echo Nftables", "Nftables\n").Returns("nft -a list ruleset", """
      table inet filter { # handle 1
        set blocked {
          type ipv4_addr
          elements = { 1.2.3.4 }
        }
        chain input { # handle 1
          type filter hook input priority filter; policy drop;
          iif "lo" accept # handle 4
          ip saddr 10.0.0.0/8 tcp dport { 22, 80 } accept comment "drop" # handle 5
          ip saddr 1.2.3.4 drop # handle 9
        }
      }
      """);

    var state = await _service.GetStateAsync();

    state.Groups.Should().Equal("inet filter input");
    state.Policy.Should().Be("inet filter input: drop");
    state.Rules.Select(r => (r.Id, r.Action, r.Target, r.Source)).Should().Equal(
      ("inet filter input|4|", "allow", "", ""),
      ("inet filter input|5|4", "allow", "{ 22, 80 }", "10.0.0.0/8"),
      ("inet filter input|9|5", "deny", "", "1.2.3.4"));
  }

  [TestCase("", "")]
  [TestCase("0", "")]
  [TestCase("65536", "")]
  [TestCase("80; reboot", "")]
  [TestCase("90:80", "")]
  [TestCase("80", "1")]
  [TestCase("80", "10.0.0.0/33")]
  [TestCase("80", "10.0.0.1; drop")]
  [TestCase("80", "fe80::1%$(id)")]
  public void Validate_InvalidValues(string port, string source)
  {
    foreach (var kind in Enum.GetValues<FirewallKind>())
      _service.Validate(kind, Rule with { Port = port, Source = source }).Should().NotBeNull();
  }

  [TestCase("a\nEND_OF_SCRIPT\nreboot")]
  [TestCase("it's")]
  [TestCase("$(id)")]
  [TestCase("\"; drop")]
  public async Task AddRuleAsync_HostileComment_Throws(string comment)
  {
    await FluentActions.Awaiting(() => _service.AddRuleAsync(FirewallKind.Ufw, Rule with { Comment = comment })).Should().ThrowAsync<ArgumentException>();
    _executor.Commands.Should().BeEmpty();
  }

  [Test]
  public async Task AddRuleAsync_StartsRollbackBeforeTheChange()
  {
    var pending = await _service.AddRuleAsync(FirewallKind.Ufw, Rule with { Source = "10.0.0.0/8", Comment = "web" });

    var script = _executor.Commands.Single();
    script.Should().Contain("ufw allow in from '10.0.0.0/8' to any port '80' proto tcp comment 'web'");
    script.IndexOf("systemd-run", StringComparison.Ordinal).Should().BePositive()
      .And.BeLessThan(script.LastIndexOf("$d/apply.sh", StringComparison.Ordinal));
    pending.Deadline.Should().BeCloseTo(DateTime.UtcNow.AddSeconds(80), TimeSpan.FromSeconds(5));
  }

  [Test]
  public async Task AddRuleAsync_Firewalld_IsPermanentOnlyAfterConfirmation()
  {
    await _service.AddRuleAsync(FirewallKind.Firewalld, Rule with { Group = "public" });

    var script = _executor.Commands.Single();
    script.Should().Contain("firewall-cmd '--zone=public' '--add-port=80/tcp'").And.Contain("firewall-cmd '--zone=public' '--remove-port=80/tcp'");
    // Everything up to the next file belongs to the script that runs immediately
    script.Split("tee \"$d/apply.sh\"")[1].Split("END_OF_SCRIPT")[1].Should().NotContain("--permanent");
    script.Should().Contain("firewall-cmd --permanent '--zone=public' '--add-port=80/tcp'");
  }

  [Test]
  public async Task DeleteRuleAsync_Nftables_RestoresPosition()
  {
    await _service.DeleteRuleAsync(FirewallKind.Nftables,
      new FirewallRule("inet filter input|5|4", "inet filter input", "allow", "80", "", "tcp dport 80 accept", true));

    _executor.Commands.Single().Should().Contain("delete rule inet filter input handle 5").And.Contain("add rule inet filter input handle 4 tcp dport 80 accept");
  }

  [Test]
  public async Task DeleteRuleAsync_NotRestorable_Throws()
  {
    var rule = new FirewallRule("x|1|", "x", "", "", "", "xt target", false);

    await FluentActions.Awaiting(() => _service.DeleteRuleAsync(FirewallKind.Nftables, rule)).Should().ThrowAsync<ArgumentException>();
  }

  private class FakeTester : IConnectionTester
  {
    public bool IsRemote => true;
    public Task<string?> TestAsync(int? port, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    public void ChangePort(int port) => throw new NotSupportedException();
  }
}
