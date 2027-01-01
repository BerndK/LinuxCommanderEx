using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class KnownHostsFileTests
{
  private const string Data = "AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
  private const string KeyText = "ssh-ed25519 " + Data;
  private static readonly HostKey Key = new("ssh-ed25519", Data);

  private string _directory = null!;
  private KnownHostsFile _file = null!;

  [SetUp]
  public void SetUp()
  {
    _directory = Directory.CreateTempSubdirectory("lcex").FullName;
    _file = new KnownHostsFile(Path.Combine(_directory, ".ssh", "known_hosts"));
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_directory, true);

  [TestCase("server", 22)]
  [TestCase("SERVER", 22)]
  [TestCase("server,10.0.0.1", 22)]
  [TestCase("10.0.0.1,server", 22)]
  [TestCase("*", 22)]
  [TestCase("ser*,!other", 22)]
  [TestCase("serve?", 22)]
  [TestCase("[server]:2222", 2222)]
  [TestCase("[server]:*", 2222)]
  [TestCase("|1|+MwR0AVFA+GyVuSH4akHDQgX870=|5/X7f8tYCFUlgi+3qLudZQbLF8I=", 22)]
  [TestCase("|1|b0+ucecQSNMoMn3WmWDYwlUIRBw=|RUcr9qRxMnuyHGSoxntd4c2rCTg=", 2222)]
  public void Find_Match(string hosts, int port)
  {
    Write($"{hosts} {KeyText} comment");

    _file.Find("Server", port).Should().Equal(new KnownHostKey(Key, false));
  }

  [TestCase("other", 22)]
  [TestCase("server", 2222)]
  [TestCase("[server]:2222", 22)]
  [TestCase("*,!server", 22)]
  [TestCase("serverx", 22)]
  [TestCase("s.rver", 22)]
  [TestCase("#server", 22)]
  [TestCase("@cert-authority server", 22)]
  [TestCase("|1|b0+ucecQSNMoMn3WmWDYwlUIRBw=|RUcr9qRxMnuyHGSoxntd4c2rCTg=", 22)]
  [TestCase("|1|invalid|hash", 22)]
  public void Find_NoMatch(string hosts, int port)
  {
    Write($"{hosts} {KeyText}");

    _file.Find("server", port).Should().BeEmpty();
  }

  [Test]
  public void Find_InvalidLines_AreIgnored()
  {
    Write($"\nserver\nserver ssh-ed25519\nserver ssh-ed25519 %%%\nserver 1024 35 1234567\n@revoked\n  server\t{KeyText}\r");

    _file.Find("server", 22).Should().Equal(new KnownHostKey(Key, false));
  }

  [Test]
  public void Find_Revoked()
  {
    Write($"@revoked server {KeyText}");

    _file.Find("server", 22).Should().Equal(new KnownHostKey(Key, true));
  }

  [Test]
  public void Find_NoFile_IsEmpty() => _file.Find("server", 22).Should().BeEmpty();

  [TestCase(22, "server")]
  [TestCase(2222, "[server]:2222")]
  public void Add_CreatesFile(int port, string expectedName)
  {
    _file.Add("Server", port, Key);

    File.ReadAllText(_file.Path).Should().Be($"{expectedName} {KeyText}\n");
    _file.Find("server", port).Should().ContainSingle();
  }

  [TestCase("# comment\r\nother x y", "# comment\r\nother x y\n")]
  [TestCase("other x y\n", "other x y\n")]
  public void Add_KeepsExistingContent(string content, string expectedStart)
  {
    Write(content);

    _file.Add("server", 22, Key);

    File.ReadAllText(_file.Path).Should().Be($"{expectedStart}server {KeyText}\n");
  }

  [TestCase("a b")]
  [TestCase("a\nb")]
  [TestCase("*")]
  [TestCase("a,b")]
  public void Add_InvalidHost_Throws(string host)
  {
    _file.Invoking(f => f.Add(host, 22, Key)).Should().Throw<ArgumentException>();

    File.Exists(_file.Path).Should().BeFalse();
  }

  private void Write(string content)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(_file.Path)!);
    File.WriteAllText(_file.Path, content);
  }
}
