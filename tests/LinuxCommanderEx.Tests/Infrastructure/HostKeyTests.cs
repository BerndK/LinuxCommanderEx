using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Renci.SshNet;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class HostKeyTests
{
  // GitHub's published host key
  private const string PublicKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
  private const string Fingerprint = "SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU";

  [TestCase(Fingerprint)]
  [TestCase("  " + Fingerprint + "  ")]
  [TestCase("256 " + Fingerprint + " root@server (ED25519)")]
  [TestCase(PublicKey)]
  [TestCase(PublicKey + " root@server")]
  [TestCase("github.com " + PublicKey)]
  public void ParseFingerprint_Valid(string text) => HostKey.ParseFingerprint(text).Should().Be(Fingerprint);

  [TestCase("")]
  [TestCase("SHA256:abc")]
  [TestCase("MD5:16:27:ac:a5:76:28:2d:36:63:1b:56:4d:eb:df:a6:48")]
  [TestCase(Fingerprint + "A")]
  [TestCase("ssh-ed25519 AAAA")]
  public void ParseFingerprint_Invalid_IsNull(string text) => HostKey.ParseFingerprint(text).Should().BeNull();

  [Test]
  public async Task Connect_InvalidStoredKey_ThrowsWithoutQuestion()
  {
    var confirmation = new TestConfirmation(true);
    var config = new RemoteSystemConfig { Host = "127.0.0.1", Port = 1, Username = "u", Password = "p", HostKey = "invalid" };
    using var executor = Create(config, confirmation);

    await executor.Invoking(e => e.ConnectAsync(CancellationToken.None)).Should().ThrowAsync<HostKeyException>().WithMessage("*invalid*");
    confirmation.Count.Should().Be(0);
  }

  [Test]
  public void FromData_ReadsTypeAndFingerprint()
  {
    var key = HostKey.FromData(Convert.FromBase64String(PublicKey.Split(' ')[1]));

    key.Type.Should().Be("ssh-ed25519");
    key.Fingerprint.Should().Be(Fingerprint);
  }

  [Test]
  public void SelectAlgorithms_PrefersKnownTypes_AndRemovesCertificates()
  {
    var info = new ConnectionInfo("h", "u", new PasswordAuthenticationMethod("u", "p"));

    HostKeyVerifier.SelectAlgorithms(info, [new KnownHostKey(new HostKey("ssh-rsa", ""), false), new KnownHostKey(new HostKey("ssh-ed25519", ""), true)]);

    info.HostKeyAlgorithms.Keys.Take(4).Should().Equal("rsa-sha2-512", "rsa-sha2-256", "ssh-rsa", "ssh-ed25519");
    info.HostKeyAlgorithms.Keys.Should().NotContain(n => n.Contains("cert"));
  }

  internal static HostKeyVerifier CreateVerifier(IHostKeyConfirmation confirmation, string? knownHostsPath = null) =>
    new(new KnownHostsFile(knownHostsPath ?? Path.Combine(Path.GetTempPath(), "lcex-tests", Guid.NewGuid().ToString("N"))),
      confirmation, NullLogger<HostKeyVerifier>.Instance);

  internal static SshCommandExecutor Create(RemoteSystemConfig config, IHostKeyConfirmation confirmation, string? knownHostsPath = null) =>
    new(NullLogger<SshCommandExecutor>.Instance, config, CreateVerifier(confirmation, knownHostsPath));
}

/// <summary>
/// Needs a test system, see <see cref="Features.SftpFileSystemTests"/>
/// </summary>
[TestFixture, Explicit]
public class HostKeyConnectionTests
{
  private const string OtherFingerprint = "SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU";
  private static readonly HostKey OtherKey = new("ssh-ed25519", "AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl");
  private string _directory = null!;
  private KnownHostsFile _knownHosts = null!;
  private RemoteSystemConfig _config = null!;

  [SetUp]
  public void SetUp()
  {
    _config = Features.SftpFileSystemTests.GetConfig();
    _directory = Directory.CreateTempSubdirectory("lcex").FullName;
    _knownHosts = new KnownHostsFile(Path.Combine(_directory, "known_hosts"));
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_directory, true);

  [Test]
  public async Task UnknownKey_Accepted_IsStoredAndNotAskedAgain()
  {
    var confirmation = new TestConfirmation(true);
    using var executor = Create(confirmation);

    // Parallel commands must not cause several questions
    await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RunAsync(executor)));

    confirmation.Count.Should().Be(1);
    _knownHosts.Find(_config.Host, _config.Port).Should().Equal(new KnownHostKey(confirmation.LastKey!, false));

    using var next = Create(confirmation);
    await RunAsync(next);
    confirmation.Count.Should().Be(1);
  }

  /// <summary>The user may need longer than the connection timeout</summary>
  [Test]
  public async Task UnknownKey_AcceptedLate_Connects()
  {
    using var executor = Create(new TestConfirmation(true, TimeSpan.FromSeconds(35)));

    await RunAsync(executor);
  }

  [Test]
  public async Task UnknownKey_ParallelConnections_AreAskedOnce()
  {
    var confirmation = new TestConfirmation(true, TimeSpan.FromSeconds(1));
    var verifier = HostKeyTests.CreateVerifier(confirmation, _knownHosts.Path);
    using var first = new SshCommandExecutor(NullLogger<SshCommandExecutor>.Instance, _config, verifier);
    using var second = new SshCommandExecutor(NullLogger<SshCommandExecutor>.Instance, _config, verifier);

    await Task.WhenAll(RunAsync(first), RunAsync(second));

    confirmation.Count.Should().Be(1);
  }

  [Test]
  public async Task UnknownKey_CannotBeStored_IsTrustedUntilTheEnd()
  {
    var confirmation = new TestConfirmation(true);
    // The folder of the file is a file
    var file = Path.Combine(_directory, "file");
    File.WriteAllText(file, "");
    var verifier = HostKeyTests.CreateVerifier(confirmation, Path.Combine(file, "known_hosts"));

    for (var i = 0; i < 2; i++)
    {
      using var executor = new SshCommandExecutor(NullLogger<SshCommandExecutor>.Instance, _config, verifier);
      await RunAsync(executor);
    }

    confirmation.Count.Should().Be(1);
  }

  [Test]
  public async Task UnknownKey_Rejected_IsAskedOnlyOnceAndNotStored()
  {
    var confirmation = new TestConfirmation(false);
    using var executor = Create(confirmation);

    for (var i = 0; i < 2; i++)
      await executor.Invoking(RunAsync).Should().ThrowAsync<HostKeyException>().WithMessage("*not accepted*");

    confirmation.Count.Should().Be(1);
    File.Exists(_knownHosts.Path).Should().BeFalse();
  }

  [Test]
  public async Task OtherKeyInFile_IsRefusedWithoutQuestion()
  {
    _knownHosts.Add(_config.Host, _config.Port, OtherKey);

    await ExpectRefusedAsync($"*{OtherFingerprint}*ssh-keygen -R*");
  }

  [Test]
  public async Task OtherKeyInConfig_IsRefused_EvenIfTheFileContainsTheRightOne()
  {
    var confirmation = new TestConfirmation(true);
    using (var executor = Create(confirmation))
      await RunAsync(executor);
    _config.HostKey = OtherFingerprint;

    await ExpectRefusedAsync($"*{OtherFingerprint}*Settings*");
  }

  [Test]
  public async Task RevokedKey_IsRefused()
  {
    var confirmation = new TestConfirmation(true);
    using (var executor = Create(confirmation))
      await RunAsync(executor);
    File.AppendAllText(_knownHosts.Path, $"@revoked * {confirmation.LastKey!.Type} {confirmation.LastKey.Data}\n");

    await ExpectRefusedAsync("*revoked*");
  }

  private SshCommandExecutor Create(IHostKeyConfirmation confirmation) => HostKeyTests.Create(_config, confirmation, _knownHosts.Path);

  private static Task RunAsync(SshCommandExecutor executor) => executor.ExecuteOrThrowAsync("true", "Failed");

  private async Task ExpectRefusedAsync(string message)
  {
    var confirmation = new TestConfirmation(true);
    using var executor = Create(confirmation);

    await executor.Invoking(RunAsync).Should().ThrowAsync<HostKeyException>().WithMessage(message);
    confirmation.Count.Should().Be(0);
  }
}

internal sealed class TestConfirmation(bool answer, TimeSpan delay = default) : IHostKeyConfirmation
{
  public int Count { get; private set; }
  public HostKey? LastKey { get; private set; }

  public async Task<bool> ConfirmAsync(RemoteSystemConfig config, HostKey key, CancellationToken cancellationToken)
  {
    Count++;
    LastKey = key;
    await Task.Delay(delay, cancellationToken);
    return answer;
  }
}
